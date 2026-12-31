package com.fenpo.android.core.connection.transfer

import android.app.PendingIntent
import android.content.Context
import android.net.Uri
import android.provider.MediaStore
import android.util.Log
import com.fenpo.android.core.connection.LinkPath
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.data.transfer.TransferHistory
import com.fenpo.android.core.data.transfer.TransferOutcome
import com.fenpo.android.core.data.transfer.TransferRecord
import com.fenpo.android.core.transport.TransferStream
import com.fenpo.android.core.transport.tls.DataConnection
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.PhotoThrow
import com.fenpo.protocol.v1.TransferAccept
import com.fenpo.protocol.v1.TransferCancel
import com.fenpo.protocol.v1.TransferOffer
import com.fenpo.protocol.v1.TransferPause
import com.fenpo.protocol.v1.TransferProgress
import com.fenpo.protocol.v1.TransferPurpose
import com.fenpo.protocol.v1.TransferState
import com.fenpo.protocol.v1.TransferStreamHeader
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.TimeoutCancellationException
import kotlinx.coroutines.async
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.cancelChildren
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.selects.select
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout
import kotlinx.coroutines.withTimeoutOrNull
import okio.EOFException
import okio.HashingSink
import okio.blackholeSink
import okio.buffer
import okio.sink
import okio.source
import java.io.File
import java.io.IOException
import java.time.Instant
import java.util.UUID
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicBoolean
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.time.Duration
import kotlin.time.Duration.Companion.days
import kotlin.time.Duration.Companion.hours
import kotlin.time.Duration.Companion.minutes
import kotlin.time.Duration.Companion.seconds

/**
 * A transfer that is still moving bytes.
 *
 * @property waiting The connection broke; the transfer goes on when the PC is back on Wi-Fi.
 * @property paused Paused here or on the PC until one of them lets it go on.
 * @property canPause Both sides can pause it.
 */
data class ActiveTransfer(
    val id: String,
    val incoming: Boolean,
    val fileName: String,
    val fileCount: Int,
    val bytesDone: Long,
    val totalBytes: Long,
    val waiting: Boolean = false,
    val paused: Boolean = false,
    val canPause: Boolean = false,
    val phone: String? = null,
)

/** Why "Send to PC" did not start. */
enum class SendResult { STARTED, NOTHING_TO_SEND, NOT_CONNECTED, NEEDS_WIFI, UNSUPPORTED }

/**
 * Files between the phone and the PC (transfer.proto, docs/ANDROID.md §9). Negotiation runs on the
 * control channel; the bytes move on a separate TLS data connection that the phone always opens,
 * in both directions, to the PC's address on Wi-Fi. Received files go to `Download/Fenpo` through
 * MediaStore, which needs no storage permission, or into a folder the user showed the PC. Runs inside
 * the connection service.
 *
 * A transfer whose connection breaks goes on where it stopped once the PC is back (protocol/README,
 * "Resuming"): the side that sends offers it again, the side that receives keeps what it has.
 */
@Singleton
class TransferManager
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val messenger: PcMessenger,
        private val history: TransferHistory,
    ) {
        private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
        private val accepts = ConcurrentHashMap<String, CompletableDeferred<TransferAccept>>()
        private val outcomes = ConcurrentHashMap<String, CompletableDeferred<TransferState>>()
        private val jobs = ConcurrentHashMap<String, Job>()
        private val fetches = ConcurrentHashMap<String, Fetch>()

        /** Transfers from the PC that run or wait; a repeated offer goes to them. */
        private val receivers = ConcurrentHashMap<String, Channel<TransferOffer>>()

        /** The folder of the phone each running transfer goes into, where the PC named one. */
        private val destinations = ConcurrentHashMap<String, String>()

        /** What arrived last, for a PC that did not get the "completed" and offers it again. */
        private val arrived = Recent<Download>()

        /** Transfers nobody wants any more; the PC may offer them again if it did not hear that. */
        private val unwanted = Recent<Unit>()
        private val notifications = TransferNotifications(context)
        private val _active = MutableStateFlow<List<ActiveTransfer>>(emptyList())

        /** Changes with every [run], `null` in between: a transfer does not wait for another PC. */
        private val currentRun = MutableStateFlow<Any?>(null)

        /** While [leave] tells the PC, nothing new starts. */
        @Volatile private var leaving = false

        /** Transfers in progress, for the Transfers tab and the notification. */
        val active: StateFlow<List<ActiveTransfer>> = _active.asStateFlow()

        /** Set by the connection service: the notification's "Cancel" goes through it. */
        var cancelIntentFor: (String) -> PendingIntent? = { null }

        /** The folder an offer's `destination_path` names, `null` when it may not go there; set by the phone's folders. */
        internal var placeFor: suspend (String) -> Place? = { null }

        /** Cancelled here while the PC was away; it hears that when it is back. */
        private val untold = ConcurrentHashMap.newKeySet<String>()

        /** Pause before a broken transfer is offered again; shorter in tests. */
        internal var retryPause: Duration = 2.seconds

        private val holds = TransferHolds()

        /** How long a transfer may stay paused; shorter in tests. */
        internal var heldAtMost: Duration = 1.days

        /** Name of the other side when it is a phone (DECISIONS #100), for what the notifications say. */
        @Volatile var phone: String? = null
            internal set

        /** Set by the connection service: "Pause" and "Continue" in the notification. */
        var pauseIntentFor: (String, Boolean) -> PendingIntent? = { _, _ -> null }

        /** Handles the PC's transfer messages until cancelled; started by the connection service. */
        suspend fun run() =
            coroutineScope {
                launch { messenger.sessions.collect { if (it.isNotEmpty()) tellUntold() } }
                handleMessages()
            }

        private suspend fun handleMessages() {
            val run = Any()
            currentRun.value = run
            try {
                messenger.incoming.collect { envelope ->
                    when (val body = envelope.body) {
                        is Envelope.Body.TransferOffer -> {
                            onOffer(body.value)
                        }

                        is Envelope.Body.TransferAccept -> {
                            accepts.remove(body.value.transfer_id)?.complete(body.value)
                        }

                        is Envelope.Body.TransferProgress -> {
                            onProgress(body.value)
                        }

                        is Envelope.Body.TransferPause -> {
                            val (id, paused) = body.value.run { transfer_id to paused }
                            if (holds.take(id, paused)) {
                                Log.i(TAG, "The PC ${if (paused) "paused" else "goes on with"} $id")
                                show(id)
                            }
                        }

                        is Envelope.Body.TransferCancel -> {
                            Log.i(TAG, "The PC cancelled ${body.value.transfer_id}")
                            jobs.remove(body.value.transfer_id)?.cancel()
                        }

                        else -> {
                            Unit
                        }
                    }
                }
            } finally {
                currentRun.compareAndSet(run, null)
            }
        }

        private suspend fun onOffer(offer: TransferOffer) {
            val id = offer.transfer_id
            val fetch = fetches.remove(id)
            val before = arrived[id]
            when {
                leaving -> decline(id, "disconnecting")
                before != null && before.isFor(offer) -> scope.launch { receiveOnce(id, before, resume = true) }
                id in unwanted || cancelledLately(id) -> decline(id, "not wanted any more")
                receivers.containsKey(id) && holds.isHeld(id) -> tellHold(id)
                receivers[id]?.trySend(offer)?.isSuccess == true -> Unit
                fetch != null -> begin(id) { receiveFetch(offer, fetch) }
                else -> begin(id) { receive(offer) }
            }
        }

        /**
         * The PC repeats an offer when it did not hear that the user cancelled here. The history knows
         * it also after Fenpo was restarted.
         */
        private suspend fun cancelledLately(id: String): Boolean {
            val since = Instant.now().minusSeconds(REMEMBERED.inWholeSeconds)
            return history.records.first().any {
                it.id == id && it.incoming && it.outcome == TransferOutcome.CANCELLED && it.at > since
            }
        }

        /**
         * Starts sending [uris] to the PC. The files are opened here, while the caller (a share
         * target) still holds the read grant; the transfer itself continues in the background.
         *
         * @param transferId The PC's id when it asked for these files (photos.proto), else a new one.
         * @param destinationPath A folder in the PC's shared folders (files.proto) instead of its
         *   download folder.
         * @param thrown How a photo left the screen; only a PC with `CAPABILITY_THROW` is told.
         */
        suspend fun send(
            uris: List<Uri>,
            transferId: String = UUID.randomUUID().toString(),
            destinationPath: String = "",
            thrown: PhotoThrow? = null,
        ): SendResult {
            if (uris.isEmpty()) return SendResult.NOTHING_TO_SEND
            if (leaving || !messenger.connected) return SendResult.NOT_CONNECTED
            if (Capability.CAPABILITY_FILE_TRANSFER !in messenger.capabilities.value) return SendResult.UNSUPPORTED
            if (!messenger.wifiOpen) return SendResult.NEEDS_WIFI
            val files = withContext(Dispatchers.IO) { uris.mapNotNull { OutgoingFile.open(context, it) } }
            if (files.isEmpty()) return SendResult.NOTHING_TO_SEND
            val shown = thrown.takeIf { Capability.CAPABILITY_THROW in messenger.capabilities.value }
            val offer = offerOf(transferId, files).copy(destination_path = destinationPath, thrown = shown)
            begin(transferId) { sendFiles(offer, files) }
            return SendResult.STARTED
        }

        /** Runs a transfer that [cancel] can find from its first message on: the other side may answer that at once. */
        private fun begin(
            id: String,
            transfer: suspend () -> Unit,
        ) {
            val job = scope.launch(start = CoroutineStart.LAZY) { transfer() }
            jobs[id] = job
            job.start()
        }

        /** Sends one new photo or video for the photo backup, without showing it among the transfers. */
        internal suspend fun backUp(file: OutgoingFile): Ending {
            if (leaving) {
                // The connection ends any moment and takes the caller with it.
                delay(LEAVE_LIMIT * 2)
                return Ending.BROKEN
            }
            val id = UUID.randomUUID().toString()
            val offer = offerOf(id, listOf(file)).copy(purpose = TransferPurpose.TRANSFER_PURPOSE_PHOTO_BACKUP)
            holds.open(id)
            val sending =
                scope.async(start = CoroutineStart.LAZY) {
                    sendResuming(offer, listOf(file), onWaiting = {}, onBytes = {})
                }
            jobs[id] = sending
            return try {
                // Ended by [leave]: the photo is still wanted.
                sending.await().takeUnless { it == Ending.CANCELLED && id in unwanted } ?: Ending.BROKEN
            } catch (e: CancellationException) {
                // Turned off here, or cancelled on the PC.
                if (!currentCoroutineContext().isActive) cancel(id)
                currentCoroutineContext().ensureActive()
                if (id in unwanted) Ending.BROKEN else Ending.CANCELLED
            } catch (e: Exception) {
                Log.w(TAG, "Backing up $id failed: ${e.message}")
                Ending.FAILED
            } finally {
                jobs.remove(id)
                holds.close(id)
            }
        }

        private fun offerOf(
            id: String,
            files: List<OutgoingFile>,
        ) = TransferOffer(
            transfer_id = id,
            files = files.map { it.info },
            total_bytes = files.sumOf { it.info.size },
            can_resume = true,
        )

        /**
         * Receives the file the phone asked for with `FileFetch` (files.proto) into [target], without
         * asking the user or listing it in Downloads: the PC answers with an offer carrying
         * [transferId]. Call before sending the request.
         *
         * @return `true` once the whole file is in [target]; `false` if it failed or did not come.
         */
        fun expect(
            transferId: String,
            target: File,
        ): CompletableDeferred<Boolean> {
            val done = CompletableDeferred<Boolean>()
            fetches[transferId] = Fetch(target, done)
            done.invokeOnCompletion {
                fetches.remove(transferId)
                // The app that wanted the file is gone; offered again it would end up in Downloads.
                unwanted[transferId] = Unit
            }
            return done
        }

        private class Fetch(
            val target: File,
            val done: CompletableDeferred<Boolean>,
        )

        /** Stops a transfer from this side, e.g. the notification's "Cancel". */
        fun cancel(id: String) {
            cancelled(id)
            jobs.remove(id)?.cancel()
        }

        private fun cancelled(id: String) {
            unwanted[id] = Unit
            scope.launch { tellCancelled(id) }
        }

        /** Pauses a transfer or lets it go on, on both sides (protocol/README, "Pausing"). */
        fun pause(
            id: String,
            paused: Boolean,
        ) {
            if (!holds.wish(id, paused)) return
            Log.i(TAG, "${if (paused) "Pausing" else "Going on with"} $id")
            show(id)
            scope.launch { tellHold(id) }
        }

        private suspend fun tellHold(id: String) {
            val paused = holds.isHeld(id)
            val wish = Envelope.Body.TransferPause(TransferPause(transfer_id = id, paused = paused))
            if (messenger.send(wish)) holds.heard(id, paused)
        }

        /** Only transfers that can go on where they stopped, with a PC that knows about pausing. */
        private fun canPause(offer: TransferOffer) =
            offer.can_resume && Capability.CAPABILITY_TRANSFER_PAUSE in messenger.capabilities.value

        /** Waits while the transfer is paused; its other limits do not run meanwhile. */
        private suspend fun untilGoesOn(id: String): Hold {
            val held = holds.of(id)
            if (!held.value) return Hold.NONE
            val run = currentRun.value
            val ended =
                withTimeoutOrNull(heldAtMost) {
                    combine(held, currentRun) { paused, now -> !paused || now !== run }.first { it }
                }
            if (ended == null) {
                Log.i(TAG, "$id was paused for too long")
                cancelled(id)
                return Hold.TOO_LONG
            }
            return if (held.value) Hold.LEFT else Hold.OVER
        }

        private enum class Hold {
            NONE,

            /** It goes on. */
            OVER,
            TOO_LONG,

            /** The connection was turned off. */
            LEFT,
        }

        /** Stops what is on its way into the folders [isIn] says yes to, and returns once its files are gone. */
        internal suspend fun stopInto(isIn: (String) -> Boolean) {
            for (id in destinations.filterValues(isIn).keys) {
                val job = jobs[id]
                cancel(id)
                withTimeoutOrNull(LEAVE_LIMIT) { job?.join() }
            }
        }

        private suspend fun tellCancelled(id: String) {
            untold += id
            if (messenger.send(Envelope.Body.TransferCancel(TransferCancel(transfer_id = id)))) untold -= id
        }

        private suspend fun tellUntold() {
            untold.toList().forEach { tellCancelled(it) }
            holds.unheard().forEach { tellHold(it) }
        }

        /**
         * Ends all transfers, also those that wait, because the user disconnects or removes the PC.
         * Returns once the PC was told, so call it while the connection is still open.
         */
        suspend fun leave() {
            leaving = true
            try {
                val running = jobs.filterValues { it.isActive }.keys.toList()
                running.forEach { id ->
                    unwanted[id] = Unit
                    jobs.remove(id)?.cancel()
                }
                val telling = scope.launch { running.forEach { tellCancelled(it) } }
                if (withTimeoutOrNull(LEAVE_LIMIT) { telling.join() } == null) telling.cancel()
            } finally {
                leaving = false
            }
        }

        /** [leave], and what this PC did not hear is not for the next one. */
        internal suspend fun leavePc() {
            leave()
            fetches.values.toList().forEach { it.done.complete(false) }
            untold.clear()
        }

        private suspend fun sendFiles(
            offer: TransferOffer,
            files: List<OutgoingFile>,
        ) {
            val id = offer.transfer_id
            val first = files.first().info.name
            holds.open(id)
            var outcome = TransferOutcome.FAILED
            val total = offer.total_bytes
            track(ActiveTransfer(id, incoming = false, first, files.size, 0, total, canPause = canPause(offer)))
            try {
                val ending = sendResuming(offer, files, { setWaiting(id, it) }) { progress(id, it) }
                outcome =
                    when (ending) {
                        Ending.COMPLETED, Ending.ALREADY_THERE -> TransferOutcome.COMPLETED
                        Ending.DECLINED -> TransferOutcome.DECLINED
                        Ending.CANCELLED -> TransferOutcome.CANCELLED
                        Ending.FAILED, Ending.BROKEN -> TransferOutcome.FAILED
                    }
            } catch (e: CancellationException) {
                outcome = TransferOutcome.CANCELLED
                throw e
            } catch (e: Exception) {
                Log.w(TAG, "Sending $id failed: ${e.message}")
            } finally {
                files.forEach { it.close() }
                holds.close(id)
                withContext(NonCancellable) {
                    finish(TransferRecord(id, first, files.size, incoming = false, Instant.now(), total, outcome))
                }
            }
        }

        /** Offers and sends until the transfer ends; [Ending.BROKEN] when the PC did not come back in time. */
        private suspend fun sendResuming(
            offer: TransferOffer,
            files: List<OutgoingFile>,
            onWaiting: (Boolean) -> Unit,
            onBytes: (Long) -> Unit,
        ): Ending {
            val run = currentRun.value
            val clock = ResumeClock()
            while (true) {
                val line = messenger.wifiLine.first()
                val ending =
                    sendOnce(offer, files) {
                        clock.onBytes(it)
                        onBytes(it)
                    }
                if (ending != Ending.BROKEN) return ending
                val hold = untilGoesOn(offer.transfer_id)
                when (hold) {
                    Hold.NONE -> Unit
                    Hold.OVER -> clock.restart()
                    Hold.TOO_LONG -> return Ending.CANCELLED
                    Hold.LEFT -> return Ending.BROKEN
                }
                if (files.any { !it.unchanged }) {
                    Log.w(TAG, "${offer.transfer_id} changed on the phone, not continued")
                    return Ending.FAILED
                }
                onWaiting(true)
                if (hold == Hold.NONE) {
                    withTimeoutOrNull(retryPause) {
                        // A session that goes on takes the offer with it: the PC has it as soon as it is back.
                        messenger.wifiLine.first { it != line && messenger.wifiGoesOn }
                    }
                }
                withTimeoutOrNull(clock.left) {
                    combine(messenger.sessions, currentRun, holds.of(offer.transfer_id)) { open, now, held ->
                        LinkPath.WIFI in open || now !== run || held
                    }.first { it }
                } ?: return Ending.BROKEN
                if (currentRun.value !== run) return Ending.BROKEN
                onWaiting(false)
                Log.i(TAG, "Offering ${offer.transfer_id} again")
            }
        }

        private suspend fun sendOnce(
            offer: TransferOffer,
            files: List<OutgoingFile>,
            onBytes: (Long) -> Unit,
        ): Ending {
            val id = offer.transfer_id
            val session = messenger.sessions.value[LinkPath.WIFI] ?: return Ending.BROKEN
            if (holds.isHeld(id)) return Ending.BROKEN
            // Then the PC has everything, and a pause has nothing to stop any more.
            val written = AtomicBoolean()

            suspend fun over() {
                combine(messenger.sessions, holds.of(id)) { open, held ->
                    open[LinkPath.WIFI] !== session || (held && !written.get())
                }.first { it }
            }
            val accepted = CompletableDeferred<TransferAccept>().also { accepts[id] = it }
            val done = CompletableDeferred<TransferState>().also { outcomes[id] = it }

            /** `null` when the Wi-Fi session ends or the transfer is paused before the PC says anything. */
            suspend fun <T> CompletableDeferred<T>.orBroken(
                limit: Duration,
                end: suspend () -> Unit = ::over,
            ): T? =
                withTimeout(limit) {
                    select {
                        onAwait { it }
                        async { end() }.onAwait { null }
                    }.also { coroutineContext.cancelChildren() }
                }
            try {
                if (!messenger.send(Envelope.Body.TransferOffer(offer), Capability.CAPABILITY_FILE_TRANSFER)) {
                    Log.w(TAG, "Offer $id not sent")
                    return Ending.BROKEN
                }
                // The PC may ask its user first.
                val accept = accepted.orBroken(ACCEPT_TIMEOUT) ?: return Ending.BROKEN
                if (!accept.accepted) return Ending.DECLINED
                if (accept.already_have) return Ending.ALREADY_THERE
                val start =
                    FilePosition.of(accept.resume_from, files.map { it.info.size }) ?: run {
                        Log.w(TAG, "The PC wants $id from ${accept.resume_from}, which is past its end")
                        return Ending.FAILED
                    }
                val line = messenger.openWifiLine() ?: return Ending.BROKEN

                // The session may go on over another connection; the file starts again where it is then.
                suspend fun cut() {
                    combine(messenger.wifiLine, holds.of(id)) { now, held ->
                        now != line || (held && !written.get())
                    }.first { it }
                }
                val ending =
                    try {
                        messenger.openDataConnection(accept.data_port)?.use { data ->
                            // Without the session nobody says that the PC is gone, and a write waits very long.
                            data.closingAfter(::cut) {
                                val header = TransferStreamHeader(transfer_id = id, offset = accept.resume_from)
                                TransferStream.writeHeader(data.sink, header)
                                write(files, start, accept.resume_from, data, onBytes)
                                written.set(true)
                                // Close only after the PC confirmed. Closing a socket with unread input sends a TCP
                                // reset, which made the PC lose the last bytes of larger files (device test, 16
                                // October): the PC's TLS 1.3 session tickets arrive on this connection and are never
                                // read. Drain them.
                                val drain = scope.launch { runCatching { data.source.readAll(blackholeSink()) } }

                                // The last bytes may still wait in the socket when the PC pauses and closes. What it
                                // said about the transfer comes over the session, maybe a little later.
                                suspend fun cutOrClosed() =
                                    coroutineScope {
                                        select {
                                            async { cut() }.onAwait { }
                                            async {
                                                drain.join()
                                                if (!holds.isHeld(id)) delay(REPORT_WAIT)
                                            }.onAwait { }
                                        }
                                        coroutineContext.cancelChildren()
                                    }
                                try {
                                    done.orBroken(CONFIRM_TIMEOUT, ::cutOrClosed)?.ending()
                                } finally {
                                    drain.cancel()
                                }
                            }
                        }
                    } catch (e: TransferFailure) {
                        throw e
                    } catch (e: IOException) {
                        Log.i(TAG, "The data connection of $id broke: ${e.message}")
                        // The PC may have ended the transfer; an older one says "failed" and forgets it.
                        if (holds.isHeld(
                                id,
                            )
                        ) {
                            null
                        } else {
                            withTimeoutOrNull(
                                REPORT_WAIT,
                            ) { done.orBroken(REPORT_WAIT * 2, ::cut) }?.ending()
                        }
                    }
                return ending ?: Ending.BROKEN
            } catch (e: TimeoutCancellationException) {
                currentCoroutineContext().ensureActive()
                if (holds.isHeld(id)) return Ending.BROKEN
                Log.w(TAG, "The PC did not answer about $id: ${e.message}")
                return Ending.FAILED
            } finally {
                accepts.remove(id, accepted)
                outcomes.remove(id, done)
            }
        }

        private fun write(
            files: List<OutgoingFile>,
            start: FilePosition,
            offset: Long,
            data: DataConnection,
            onBytes: (Long) -> Unit,
        ) {
            var sent = offset
            for (index in start.index until files.size) {
                val file = files[index]
                val from = if (index == start.index) start.within else 0
                val before = sent
                val source = file.source(from)
                try {
                    TransferStream.copyExactly(source, data.sink, file.info.size - from) { n -> onBytes(before + n) }
                } catch (e: EOFException) {
                    throw TransferFailure("${file.info.name} got shorter", e)
                }
                sent += file.info.size - from
            }
        }

        private fun TransferState.ending(): Ending =
            when (this) {
                TransferState.TRANSFER_STATE_COMPLETED -> Ending.COMPLETED
                TransferState.TRANSFER_STATE_CANCELLED -> Ending.CANCELLED
                else -> Ending.FAILED
            }

        private suspend fun decline(
            id: String,
            why: String,
        ) {
            Log.i(TAG, "Declining $id: $why")
            messenger.send(Envelope.Body.TransferAccept(TransferAccept(transfer_id = id, accepted = false)))
        }

        private suspend fun placeOf(offer: TransferOffer): Place? =
            if (offer.destination_path.isEmpty()) DownloadsPlace(context) else placeFor(offer.destination_path)

        private suspend fun receive(offer: TransferOffer) {
            val id = offer.transfer_id
            val place = placeOf(offer)
            when {
                place == null -> return decline(id, "the folder may not be written to")
                !sizesAddUp(offer) -> return decline(id, "the file sizes do not add up to the total")
                offer.files.isEmpty() -> return decline(id, "no files")
                !messenger.wifiOpen -> return decline(id, "no Wi-Fi")
                !hasRoomFor(offer.total_bytes, place) -> return decline(id, "no room")
            }
            val first = FileNames.safe(offer.files.first().name)
            val offers = Channel<TransferOffer>(Channel.CONFLATED).also { receivers[id] = it }
            if (offer.destination_path.isNotEmpty()) destinations[id] = offer.destination_path
            var download = Download(context, offer, place)
            var outcome = TransferOutcome.FAILED
            // The transfer was shown as failed already and nothing happened since.
            var silent = false
            // An offer that came when everything was here: the PC did not hear that.
            var unanswered: TransferOffer? = null

            suspend fun end() {
                if (silent) return
                silent = true
                val uri = download.firstUri?.takeIf { outcome == TransferOutcome.COMPLETED }?.toString()
                val count = offer.files.size
                finish(TransferRecord(id, first, count, true, Instant.now(), offer.total_bytes, outcome, uri))
            }

            fun shown() =
                ActiveTransfer(
                    id,
                    incoming = true,
                    first,
                    offer.files.size,
                    download.bytes,
                    offer.total_bytes,
                    canPause = canPause(offer),
                )

            /** What the PC offers again, `null` when that does not come any more. */
            suspend fun offeredAgain(): TransferOffer? {
                while (untilGoesOn(id) != Hold.TOO_LONG) {
                    when (val came = offers.receiveInThisRun(id, SHOWN_WAITING)) {
                        is Came.Offered -> {
                            return came.offer
                        }

                        Came.Paused -> {
                            continue
                        }

                        Came.Nothing -> {
                            // The PC has given up by now, or the connection was turned off. If the PC comes
                            // back after all, the bytes are still here.
                            end()
                            return withTimeoutOrNull(KEPT_WAITING) { offers.receive() }
                        }
                    }
                }
                outcome = TransferOutcome.CANCELLED
                return null
            }
            if (offer.can_resume) holds.open(id)
            track(shown())
            try {
                while (true) {
                    val (ending, repeated) = receiveUntilOffered(id, download, offer.can_resume, offers)
                    if (download.complete) {
                        unanswered = repeated
                        break
                    }
                    if (ending != Ending.BROKEN) break
                    setWaiting(id, true)
                    val next = repeated ?: offeredAgain() ?: break
                    // The user may have taken the permission back in the meantime.
                    val nextPlace = placeOf(next)
                    if (nextPlace == null) {
                        decline(id, "the folder may not be written to any more")
                        break
                    }
                    if (!download.isFor(next)) {
                        Log.i(TAG, "The files of $id changed on the PC, starting over")
                        download.discard()
                        if (!sizesAddUp(next) || !hasRoomFor(next.total_bytes, nextPlace)) {
                            decline(id, "the new files do not fit")
                            break
                        }
                        download = Download(context, next, nextPlace)
                    }
                    if (silent) {
                        silent = false
                        track(shown())
                    } else {
                        setWaiting(id, false)
                    }
                }
            } catch (e: CancellationException) {
                outcome = TransferOutcome.CANCELLED
                throw e
            } finally {
                receivers.remove(id, offers)
                destinations.remove(id)
                jobs.remove(id)
                holds.close(id)
                withContext(NonCancellable) {
                    if (download.complete) {
                        outcome = TransferOutcome.COMPLETED
                        arrived[id] = download
                    } else {
                        download.discard()
                    }
                    end()
                    if (download.complete) (unanswered ?: offers.tryReceive().getOrNull())?.let { onOffer(it) }
                }
            }
        }

        private sealed interface Came {
            class Offered(
                val offer: TransferOffer,
            ) : Came

            data object Paused : Came

            /** Not within the limit, or the connection was turned off. */
            data object Nothing : Came
        }

        private suspend fun Channel<TransferOffer>.receiveInThisRun(
            id: String,
            limit: Duration,
        ): Came {
            val run = currentRun.value ?: return Came.Nothing
            return withTimeoutOrNull(limit) {
                select {
                    onReceive { Came.Offered(it) }
                    async { holds.of(id).first { it } }.onAwait { Came.Paused }
                    async { currentRun.first { it !== run } }.onAwait { Came.Nothing }
                }.also { coroutineContext.cancelChildren() }
            } ?: Came.Nothing
        }

        /** One attempt; a pause ends it, and so does a repeated offer: then the PC knows better that it is dead. */
        private suspend fun receiveUntilOffered(
            id: String,
            download: Download,
            resume: Boolean,
            offers: Channel<TransferOffer>,
        ): Pair<Ending, TransferOffer?> =
            coroutineScope {
                val attempt = async { receiveOnce(id, download, resume) }
                val pause = async { holds.of(id).first { it } }
                select {
                    attempt.onAwait { it to null }
                    pause.onAwait {
                        attempt.cancelAndJoin()
                        Ending.BROKEN to null
                    }
                    offers.onReceive { next ->
                        attempt.cancelAndJoin()
                        Ending.BROKEN to next
                    }
                }.also { pause.cancel() }
            }

        /**
         * Accepts [download] from where it stands and receives the rest.
         *
         * @param resume The PC offers the transfer again after an interruption, so a broken connection
         *   is not reported as a failure.
         */
        private suspend fun receiveOnce(
            id: String,
            download: Download,
            resume: Boolean,
        ): Ending {
            val from = download.resumeFrom()
            try {
                val accept = TransferAccept(transfer_id = id, accepted = true, data_port = 0, resume_from = from)
                messenger.send(Envelope.Body.TransferAccept(accept))
                // The PC fails the transfer when the phone has not connected within 30 s.
                val (line, data) =
                    withTimeout(CONNECT_TIMEOUT) {
                        messenger.openWifiLine() to messenger.openDataConnection(0)
                    }
                if (data == null) throw IOException("No Wi-Fi")
                data.use {
                    // The PC offers it again as soon as the session has another connection.
                    data.closingAfter({ messenger.wifiLine.first { it != line } }) {
                        data.setReadTimeout(READ_TIMEOUT)
                        TransferStream.writeHeader(data.sink, TransferStreamHeader(transfer_id = id, offset = from))
                        download.receive(data.source) { progress(id, it, report = true) }
                        report(id, TransferState.TRANSFER_STATE_COMPLETED, download.bytes)
                    }
                }
                return Ending.COMPLETED
            } catch (e: Exception) {
                currentCoroutineContext().ensureActive()
                // Not told that everything is there, the PC offers it again and hears it then.
                if (download.complete) return Ending.COMPLETED
                Log.w(TAG, "Receiving $id stopped after ${download.bytes} bytes: ${e.message}")
                if (resume && e !is TransferFailure) return Ending.BROKEN
                report(id, TransferState.TRANSFER_STATE_FAILED)
                return Ending.FAILED
            }
        }

        private suspend fun report(
            id: String,
            state: TransferState,
            bytes: Long = 0,
        ): Boolean =
            messenger.send(
                Envelope.Body.TransferProgress(TransferProgress(transfer_id = id, bytes_done = bytes, state = state)),
            )

        /**
         * Runs [block] and cuts the connection when that is cancelled or [end] returns: a blocking
         * read or write notices nothing else.
         */
        private suspend fun <T> DataConnection.closingAfter(
            end: suspend () -> Unit,
            block: suspend () -> T,
        ): T =
            coroutineScope {
                val finished = AtomicBoolean()
                val cutter = launch { end() }
                cutter.invokeOnCompletion { if (!finished.get()) abort() }
                try {
                    withContext(Dispatchers.IO) { block() }
                } finally {
                    finished.set(true)
                    cutter.cancel()
                }
            }

        /** A file the phone asked for: one file, into the asker's own place, no history or notification. */
        private suspend fun receiveFetch(
            offer: TransferOffer,
            fetch: Fetch,
        ) {
            val id = offer.transfer_id
            val file = offer.files.singleOrNull()
            if (file == null || !messenger.wifiOpen) {
                messenger.send(Envelope.Body.TransferAccept(TransferAccept(transfer_id = id, accepted = false)))
                fetch.done.complete(false)
                return
            }
            var data: DataConnection? = null
            val partial = File(fetch.target.path + PARTIAL)
            try {
                messenger.send(
                    Envelope.Body.TransferAccept(TransferAccept(transfer_id = id, accepted = true, data_port = 0)),
                )
                data = withTimeout(CONNECT_TIMEOUT) { messenger.openDataConnection(0) } ?: throw IOException("No Wi-Fi")
                data.setReadTimeout(READ_TIMEOUT)
                TransferStream.writeHeader(data.sink, TransferStreamHeader(transfer_id = id))
                fetch.target.parentFile?.mkdirs()
                val hashing = HashingSink.sha256(partial.sink())
                hashing.buffer().use { sink -> TransferStream.copyExactly(data.source, sink, file.size) {} }
                if (file.sha256.size > 0 &&
                    hashing.hash != file.sha256
                ) {
                    throw IOException("SHA-256 mismatch for ${file.name}")
                }
                if (!partial.renameTo(fetch.target)) throw IOException("Cannot keep ${fetch.target.name}")
                messenger.send(
                    Envelope.Body.TransferProgress(
                        TransferProgress(
                            transfer_id = id,
                            bytes_done = file.size,
                            state = TransferState.TRANSFER_STATE_COMPLETED,
                        ),
                    ),
                )
                fetch.done.complete(true)
            } catch (e: CancellationException) {
                fetch.done.complete(false)
                throw e
            } catch (e: Exception) {
                Log.w(TAG, "Fetching $id failed: ${e.message}")
                messenger.send(
                    Envelope.Body.TransferProgress(
                        TransferProgress(transfer_id = id, state = TransferState.TRANSFER_STATE_FAILED),
                    ),
                )
                fetch.done.complete(false)
            } finally {
                data?.close()
                partial.delete()
                jobs.remove(id)
            }
        }

        /**
         * The room check uses the declared total, so the total must be what the files really add up to;
         * a count cap stops an offer of thousands of entries. Overflow counts as a mismatch.
         */
        private fun sizesAddUp(offer: TransferOffer): Boolean {
            if (offer.files.size > MAX_FILES) return false
            var sum = 0L
            for (file in offer.files) {
                if (file.size < 0 || file.size > Long.MAX_VALUE - sum) return false
                sum += file.size
            }
            return sum == offer.total_bytes
        }

        /** Where nobody can tell, writing shows it. */
        private fun hasRoomFor(
            bytes: Long,
            place: Place,
        ): Boolean = place.freeBytes()?.let { it - bytes > FREE_SPACE_MARGIN } ?: true

        private var lastReport = 0L

        private fun progress(
            id: String,
            done: Long,
            report: Boolean = false,
        ) {
            _active.update { list -> list.map { if (it.id == id) it.copy(bytesDone = done) else it } }
            val now = System.currentTimeMillis()
            if (now - lastReport < PROGRESS_INTERVAL_MS) return
            lastReport = now
            show(id)
            if (report) scope.launch { report(id, TransferState.TRANSFER_STATE_IN_PROGRESS, done) }
        }

        private fun setWaiting(
            id: String,
            waiting: Boolean,
        ) {
            _active.update { list -> list.map { if (it.id == id) it.copy(waiting = waiting) else it } }
            show(id)
        }

        private fun show(id: String) {
            val paused = holds.isHeld(id)
            _active.update { list -> list.map { if (it.id == id) it.copy(paused = paused) else it } }
            _active.value.firstOrNull { it.id == id }?.let(::notify)
        }

        private fun notify(transfer: ActiveTransfer) =
            notifications.progress(
                transfer,
                phone = phone,
                cancel = cancelIntentFor(transfer.id),
                pause = if (transfer.canPause) pauseIntentFor(transfer.id, !transfer.paused) else null,
            )

        private fun onProgress(progress: TransferProgress) {
            when (progress.state) {
                TransferState.TRANSFER_STATE_COMPLETED,
                TransferState.TRANSFER_STATE_FAILED,
                TransferState.TRANSFER_STATE_CANCELLED,
                -> outcomes[progress.transfer_id]?.complete(progress.state)

                else -> Unit
            }
        }

        private fun track(transfer: ActiveTransfer) {
            _active.update { it + transfer.copy(phone = phone) }
            notify(transfer)
        }

        private suspend fun finish(record: TransferRecord) {
            if (!record.incoming) jobs.remove(record.id)
            _active.update { list -> list.filterNot { it.id == record.id } }
            notifications.finished(record, phone)
            history.add(record.copy(phone = phone))
            Log.i(TAG, "${if (record.incoming) "Received" else "Sent"} ${record.fileCount} file(s): ${record.outcome}")
        }

        private companion object {
            const val TAG = "FenpoTransfer"
            const val PARTIAL = ".part"
            const val PROGRESS_INTERVAL_MS = 500L
            const val FREE_SPACE_MARGIN = 200L * 1024 * 1024
            const val MAX_FILES = 500
            val ACCEPT_TIMEOUT = 120.seconds
            val CONFIRM_TIMEOUT = 30.seconds
            val CONNECT_TIMEOUT = 30.seconds
            val READ_TIMEOUT = 30.seconds
            val REPORT_WAIT = 2.seconds
            val LEAVE_LIMIT = 1.seconds

            /** As long as the PC may offer a transfer again. */
            val REMEMBERED = 1.hours

            // The PC gives up after ten minutes without a new byte; what arrived is kept for an hour in all.
            val SHOWN_WAITING = 11.minutes
            val KEPT_WAITING = 49.minutes
        }
    }

/** The last few transfers by id. */
private class Recent<T : Any> {
    private val entries =
        object : LinkedHashMap<String, T>() {
            override fun removeEldestEntry(eldest: Map.Entry<String, T>) = size > MAX
        }

    operator fun get(id: String): T? = synchronized(entries) { entries[id] }

    operator fun set(
        id: String,
        value: T,
    ) = synchronized(entries) { entries[id] = value }

    operator fun contains(id: String): Boolean = get(id) != null

    private companion object {
        const val MAX = 32
    }
}

/** File names from the other side, made safe for MediaStore. */
internal object FileNames {
    private const val MAX = 120

    /** Drops any path, control characters and characters Android file systems reject. */
    fun safe(name: String): String {
        val base = name.substringAfterLast('/').substringAfterLast('\\')
        val cleaned = base.filter { it >= ' ' && it !in "\"*:<>?|" }.trim().trimStart('.')
        return cleaned.ifEmpty { "file" }.take(MAX)
    }
}
