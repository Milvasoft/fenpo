package com.fenpo.android.core.connection.host

import android.content.Context
import android.net.Uri
import android.util.Log
import com.fenpo.android.core.connection.transfer.ActiveTransfer
import com.fenpo.android.core.connection.transfer.Download
import com.fenpo.android.core.connection.transfer.DownloadsPlace
import com.fenpo.android.core.connection.transfer.OutgoingFile
import com.fenpo.android.core.connection.transfer.TransferFailure
import com.fenpo.android.core.connection.transfer.TransferNotifications
import com.fenpo.android.core.data.transfer.TransferHistory
import com.fenpo.android.core.data.transfer.TransferOutcome
import com.fenpo.android.core.data.transfer.TransferRecord
import com.fenpo.android.core.host.Guest
import com.fenpo.android.core.host.GuestSession
import com.fenpo.android.core.transport.TransferStream
import com.fenpo.android.core.transport.tls.DataConnection
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.TransferAccept
import com.fenpo.protocol.v1.TransferCancel
import com.fenpo.protocol.v1.TransferOffer
import com.fenpo.protocol.v1.TransferProgress
import com.fenpo.protocol.v1.TransferState
import com.fenpo.protocol.v1.TransferStreamHeader
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineExceptionHandler
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import java.io.IOException
import java.time.Instant
import java.util.UUID
import java.util.concurrent.ConcurrentHashMap
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.time.Duration.Companion.minutes
import kotlin.time.Duration.Companion.seconds

/**
 * Files between this phone and the phones that use it (transfer.proto), on the PC's side of the protocol:
 * the other phone opens every data connection. What comes goes to `Download/Fenpo`, like from a PC.
 */
@Singleton
internal class GuestFiles
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val history: TransferHistory,
    ) {
        private class Receiving(
            val guest: Guest,
            val download: Download,
        ) {
            /** Where the connection must go on, as this phone said. */
            @Volatile var from = 0L

            @Volatile var data: DataConnection? = null

            /** One data connection writes at a time. */
            val turn = Mutex()

            /** Gives up when nobody goes on. */
            @Volatile var end: Job? = null
        }

        private class Sending(
            val session: GuestSession,
            val files: List<OutgoingFile>,
        ) {
            val accepted = CompletableDeferred<Boolean>()
            val outcome = CompletableDeferred<TransferOutcome>()

            @Volatile var data: DataConnection? = null
        }

        private val receiving = ConcurrentHashMap<String, Receiving>()
        private val sending = ConcurrentHashMap<String, Sending>()
        private val notifications = TransferNotifications(context)
        private val scope =
            CoroutineScope(
                SupervisorJob() + Dispatchers.IO +
                    CoroutineExceptionHandler { _, e -> Log.w(TAG, "Transfer failed: ${e.message}") },
            )

        suspend fun onMessage(
            session: GuestSession,
            envelope: Envelope,
        ) {
            when (val body = envelope.body) {
                is Envelope.Body.TransferOffer -> {
                    onOffer(session, body.value, envelope.id)
                }

                is Envelope.Body.TransferAccept -> {
                    of(
                        session,
                        body.value.transfer_id,
                    )?.accepted?.complete(body.value.accepted)
                }

                is Envelope.Body.TransferProgress -> {
                    onProgress(session, body.value)
                }

                is Envelope.Body.TransferCancel -> {
                    onCancel(session, body.value.transfer_id)
                }

                else -> {
                    Unit
                }
            }
        }

        private fun of(
            session: GuestSession,
            id: String,
        ) = sending[id]?.takeIf { it.session.guest == session.guest }

        private suspend fun onOffer(
            session: GuestSession,
            offer: TransferOffer,
            replyTo: Long,
        ) {
            val id = offer.transfer_id
            val known = receiving[id]?.takeIf { it.guest == session.guest && it.download.isFor(offer) }
            // What the old connection still brings would come twice.
            known?.data?.abort()
            val next = known ?: if (takes(id, offer)) Receiving(session.guest, Download(context, offer)) else null
            val accept =
                if (next == null) {
                    TransferAccept(transfer_id = id, accepted = false)
                } else {
                    val from = next.turn.withLock { withContext(Dispatchers.IO) { next.download.resumeFrom() } }
                    next.from = if (offer.can_resume) from else 0
                    if (!offer.can_resume && from > 0) next.download.discard()
                    receiving[id] = next
                    giveUpLater(id, next)
                    TransferAccept(transfer_id = id, accepted = true, resume_from = next.from)
                }
            session.send(Envelope.Body.TransferAccept(accept), replyTo)
        }

        private fun takes(
            id: String,
            offer: TransferOffer,
        ): Boolean {
            val sizes = offer.files.map { it.size }
            val adds =
                sizes.all { it >= 0 } &&
                    sizes.fold(0L) { sum, size -> if (sum < 0 || size > Long.MAX_VALUE - sum) -1 else sum + size } ==
                    offer.total_bytes
            return id.isNotEmpty() &&
                !receiving.containsKey(id) &&
                receiving.size < MOST_AT_ONCE &&
                offer.files.size in 1..MOST_FILES &&
                offer.destination_path.isEmpty() &&
                adds &&
                DownloadsPlace(context).freeBytes() - offer.total_bytes > FREE_SPACE
        }

        /** What arrived is kept for a while, as the sender offers it again after a break. */
        private fun giveUpLater(
            id: String,
            transfer: Receiving,
        ) {
            transfer.end?.cancel()
            transfer.end =
                scope.launch {
                    delay(KEEP)
                    if (transfer.data == null) finishReceiving(id, transfer, TransferOutcome.FAILED)
                }
        }

        suspend fun transfer(
            guest: Guest,
            header: TransferStreamHeader,
            data: DataConnection,
        ) {
            val id = header.transfer_id
            val going = sending[id]?.takeIf { it.session.guest == guest }
            val coming = receiving[id]?.takeIf { it.guest == guest && it.from == header.offset }
            when {
                going != null && header.offset == 0L -> give(id, going, data)
                coming != null -> coming.turn.withLock { take(id, coming, data) }
                else -> Log.w(TAG, "Nobody waits for $id")
            }
        }

        private suspend fun take(
            id: String,
            transfer: Receiving,
            data: DataConnection,
        ) {
            val offer = transfer.download.offer
            transfer.end?.cancel()
            transfer.data = data
            var shown = 0L
            val outcome =
                try {
                    withContext(Dispatchers.IO) {
                        transfer.download.receive(data.source) { done ->
                            val now = System.nanoTime()
                            if (now - shown > SHOW_EVERY) {
                                shown = now
                                show(id, offer, incoming = true, done, transfer.guest.name)
                            }
                        }
                    }
                    TransferOutcome.COMPLETED
                } catch (e: TransferFailure) {
                    Log.w(TAG, "Not received: ${e.message}")
                    TransferOutcome.FAILED
                } catch (e: IOException) {
                    Log.i(TAG, "Interrupted after ${transfer.download.bytes} bytes: ${e.message}")
                    null
                } finally {
                    transfer.data = null
                }
            when {
                outcome != null -> finishReceiving(id, transfer, outcome)
                offer.can_resume -> giveUpLater(id, transfer)
                else -> finishReceiving(id, transfer, TransferOutcome.FAILED)
            }
        }

        private suspend fun finishReceiving(
            id: String,
            transfer: Receiving,
            outcome: TransferOutcome,
        ) {
            if (!receiving.remove(id, transfer)) return
            transfer.end?.cancel()
            val download = transfer.download
            if (outcome != TransferOutcome.COMPLETED) withContext(Dispatchers.IO) { download.discard() }
            session(transfer.guest)?.let { tell(it, id, outcome, download.bytes) }
            val uri = download.firstUri?.toString()
            finished(id, download.offer, incoming = true, outcome, transfer.guest.name, uri)
        }

        private val sessions = ConcurrentHashMap<String, GuestSession>()

        private fun session(guest: Guest) = sessions[guest.id]

        private suspend fun tell(
            session: GuestSession,
            id: String,
            outcome: TransferOutcome,
            bytes: Long,
        ) {
            val state =
                when (outcome) {
                    TransferOutcome.COMPLETED -> TransferState.TRANSFER_STATE_COMPLETED
                    TransferOutcome.CANCELLED -> TransferState.TRANSFER_STATE_CANCELLED
                    else -> TransferState.TRANSFER_STATE_FAILED
                }
            try {
                session.send(
                    Envelope.Body.TransferProgress(
                        TransferProgress(transfer_id = id, bytes_done = bytes, state = state),
                    ),
                )
            } catch (e: IOException) {
                Log.i(TAG, "Not told: ${e.message}")
            }
        }

        /** Offers the files behind [uris] to the phone of [session]. */
        fun send(
            session: GuestSession,
            uris: List<Uri>,
        ) {
            scope.launch {
                val files = uris.take(MOST_FILES).mapNotNull { OutgoingFile.open(context, it) }
                try {
                    if (files.isNotEmpty()) send(session, files, UUID.randomUUID().toString())
                } finally {
                    files.forEach { it.close() }
                }
            }
        }

        private suspend fun send(
            session: GuestSession,
            files: List<OutgoingFile>,
            id: String,
        ) {
            val offer =
                TransferOffer(
                    transfer_id = id,
                    files = files.map { it.info },
                    total_bytes = files.sumOf { it.info.size },
                )
            val transfer = Sending(session, files)
            sending[id] = transfer
            val name = session.guest.name
            show(id, offer, incoming = false, 0, name)
            val outcome =
                try {
                    session.send(Envelope.Body.TransferOffer(offer))
                    when (withTimeoutOrNull(ANSWER) { transfer.accepted.await() }) {
                        true -> transfer.outcome.await()
                        false -> TransferOutcome.DECLINED
                        null -> TransferOutcome.FAILED
                    }
                } catch (e: IOException) {
                    Log.w(TAG, "Not offered: ${e.message}")
                    TransferOutcome.FAILED
                } finally {
                    sending.remove(id)
                    transfer.data?.abort()
                }
            finished(id, offer, incoming = false, outcome, name, uri = null)
        }

        private suspend fun give(
            id: String,
            transfer: Sending,
            data: DataConnection,
        ) {
            transfer.data = data
            val infos = transfer.files.map { it.info }
            val offer = TransferOffer(transfer_id = id, files = infos, total_bytes = infos.sumOf { it.size })
            try {
                withContext(Dispatchers.IO) {
                    var done = 0L
                    var shown = 0L
                    for (file in transfer.files) {
                        file.source(0).let { source ->
                            var left = file.info.size
                            while (left > 0) {
                                val part = minOf(left, PART)
                                TransferStream.copyExactly(source, data.sink, part)
                                left -= part
                                done += part
                                val now = System.nanoTime()
                                if (now - shown <= SHOW_EVERY) continue
                                shown = now
                                show(id, offer, incoming = false, done, transfer.session.guest.name)
                            }
                        }
                    }
                    data.sink.flush()
                }
                // It says that everything is there; closing before could cost it the end.
                withTimeoutOrNull(ANSWER) { transfer.outcome.await() }
                transfer.outcome.complete(TransferOutcome.FAILED)
            } catch (e: IOException) {
                // It may have said why before the connection went.
                withTimeoutOrNull(REASON) { transfer.outcome.await() }
                Log.w(TAG, "Not sent: ${e.message}")
                transfer.outcome.complete(TransferOutcome.FAILED)
            }
        }

        private fun onProgress(
            session: GuestSession,
            progress: TransferProgress,
        ) {
            val transfer = of(session, progress.transfer_id) ?: return
            when (progress.state) {
                TransferState.TRANSFER_STATE_COMPLETED -> transfer.outcome.complete(TransferOutcome.COMPLETED)
                TransferState.TRANSFER_STATE_CANCELLED -> transfer.outcome.complete(TransferOutcome.CANCELLED)
                TransferState.TRANSFER_STATE_FAILED -> transfer.outcome.complete(TransferOutcome.FAILED)
                else -> Unit
            }
        }

        private suspend fun onCancel(
            session: GuestSession,
            id: String,
        ) {
            of(session, id)?.let {
                it.accepted.complete(true)
                it.outcome.complete(TransferOutcome.CANCELLED)
            }
            receiving[id]?.takeIf { it.guest == session.guest }?.let {
                it.data?.abort()
                finishReceiving(id, it, TransferOutcome.CANCELLED)
            }
        }

        fun came(session: GuestSession) {
            sessions[session.guest.id] = session
        }

        /** What it was sending waits for it; what it was given has failed. */
        fun left(session: GuestSession) {
            sessions.remove(session.guest.id, session)
            sending.values.filter { it.session === session }.forEach {
                it.accepted.complete(true)
                it.outcome.complete(TransferOutcome.FAILED)
            }
        }

        /** "Cancel" on the notification. */
        fun cancel(id: String) {
            scope.launch {
                val going = sending[id]
                val coming = receiving[id]
                val session = going?.session ?: coming?.let { session(it.guest) }
                runCatching { session?.send(Envelope.Body.TransferCancel(TransferCancel(transfer_id = id))) }
                going?.accepted?.complete(true)
                going?.outcome?.complete(TransferOutcome.CANCELLED)
                coming?.data?.abort()
                coming?.let { finishReceiving(id, it, TransferOutcome.CANCELLED) }
            }
        }

        private fun show(
            id: String,
            offer: TransferOffer,
            incoming: Boolean,
            done: Long,
            name: String,
        ) {
            val first = offer.files.first().name
            notifications.progress(
                ActiveTransfer(id, incoming, first, offer.files.size, done, offer.total_bytes),
                cancel = PhoneHostService.cancelTransfer(context, id),
                pause = null,
                phone = name,
            )
        }

        private suspend fun finished(
            id: String,
            offer: TransferOffer,
            incoming: Boolean,
            outcome: TransferOutcome,
            name: String,
            uri: String?,
        ) {
            val first = offer.files.first().name
            val record =
                TransferRecord(
                    id,
                    first,
                    offer.files.size,
                    incoming,
                    Instant.now(),
                    offer.total_bytes,
                    outcome,
                    uri.takeIf { outcome == TransferOutcome.COMPLETED },
                    phone = name,
                )
            notifications.finished(record, phone = name)
            history.add(record)
            Log.i(TAG, "${if (incoming) "Received" else "Sent"} ${offer.files.size} file(s): $outcome")
        }

        private companion object {
            const val TAG = "FenpoHost"
            const val MOST_AT_ONCE = 8
            const val MOST_FILES = 500
            const val FREE_SPACE = 200L * 1024 * 1024
            const val PART = 1024L * 1024
            const val SHOW_EVERY = 500_000_000L
            val KEEP = 10.minutes
            val ANSWER = 60.seconds
            val REASON = 2.seconds
        }
    }
