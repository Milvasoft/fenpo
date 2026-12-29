package com.fenpo.android.core.connection.photos

import android.util.Log
import com.fenpo.android.core.connection.LinkPath
import com.fenpo.android.core.connection.PcFeature
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.transfer.Ending
import com.fenpo.android.core.connection.transfer.OutgoingFile
import com.fenpo.android.core.connection.transfer.TransferManager
import com.fenpo.android.core.data.photobackup.PhotoBackupProgress
import com.fenpo.android.core.data.photobackup.PhotoBackupRepository
import com.fenpo.android.core.data.photobackup.PhotoBackupSettings
import com.fenpo.protocol.v1.Capability
import dagger.Binds
import dagger.Module
import dagger.Provides
import dagger.hilt.InstallIn
import dagger.hilt.components.SingletonComponent
import dagger.multibindings.IntoSet
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.conflate
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.merge
import kotlinx.coroutines.flow.produceIn
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.time.Duration
import kotlin.time.Duration.Companion.hours
import kotlin.time.Duration.Companion.minutes
import kotlin.time.Duration.Companion.seconds

/** What the photo backup is doing, for Settings > Photo backup. */
sealed interface PhotoBackupStatus {
    data object Off : PhotoBackupStatus

    /** The PC is not on Wi-Fi with this phone, or its Fenpo has no backup. */
    data object WaitingForPc : PhotoBackupStatus

    /** The PC is there, but only over a VPN that uses mobile data now. */
    data object WaitingForWifi : PhotoBackupStatus

    /** The backup is turned off on the PC; it is asked again when it connects the next time. */
    data object RefusedByPc : PhotoBackupStatus

    data object UpToDate : PhotoBackupStatus

    /** The PC could not save photos; they are tried again later. */
    data class NotSaved(
        val count: Int,
    ) : PhotoBackupStatus

    /** @property left Photos still to go, this one included. */
    data class Sending(
        val left: Int,
    ) : PhotoBackupStatus
}

/** Where [PhotoBackup] says what it does. */
@Singleton
class PhotoBackupState
    @Inject
    constructor() {
        private val _status = MutableStateFlow<PhotoBackupStatus>(PhotoBackupStatus.Off)
        val status: StateFlow<PhotoBackupStatus> = _status.asStateFlow()

        internal fun set(status: PhotoBackupStatus) {
            _status.value = status
        }
    }

/** Sends one photo; the transfers do it, tests pretend. */
internal fun interface PhotoSender {
    suspend fun send(file: OutgoingFile): Ending
}

/**
 * Photo backup: new photos and videos go to the PC by themselves over Wi-Fi (protocol/README,
 * "Photo backup"). It runs with the connection, so it needs no work schedule of its own; what is
 * done is stored after every item, and the PC says when it has one already.
 */
@Singleton
internal class PhotoBackup
    @Inject
    constructor(
        private val messenger: PcMessenger,
        private val repository: PhotoBackupRepository,
        private val photos: NewPhotos,
        private val sender: PhotoSender,
        private val state: PhotoBackupState,
    ) : PcFeature {
        /** Between two rounds when photos failed; shorter in tests. */
        internal var retryPause: Duration = 1.minutes

        /** A burst of photos is looked up once. */
        internal var settle: Duration = 3.seconds

        override suspend fun run() {
            try {
                // A photo that is on its way when mobile data starts to pay for it stops too.
                combine(repository.settings, messenger.metered, ::Pair).distinctUntilChanged().collectLatest {
                    val (settings, metered) = it
                    when {
                        !settings.enabled -> state.set(PhotoBackupStatus.Off)
                        metered -> state.set(PhotoBackupStatus.WaitingForWifi)
                        else -> backUp(settings)
                    }
                }
            } finally {
                state.set(PhotoBackupStatus.Off)
            }
        }

        /** The Wi-Fi session to a PC that takes a backup, else `null`. */
        private val target: Flow<Any?> =
            combine(messenger.sessions, messenger.capabilities) { sessions, capabilities ->
                sessions[LinkPath.WIFI]?.takeIf { Capability.CAPABILITY_PHOTO_BACKUP in capabilities }
            }.distinctUntilChanged()

        private suspend fun backUp(settings: PhotoBackupSettings): Unit =
            coroutineScope {
                // Photos may also have come while the PC was away.
                val changes = merge(photos.changes, target.map { }).conflate().produceIn(this)
                var round = BackupRound()
                var roundPc: Any? = null
                while (true) {
                    if (target.first() == null) state.set(PhotoBackupStatus.WaitingForPc)
                    val pc = target.first { it != null }
                    if (pc !== roundPc) {
                        round = BackupRound()
                        roundPc = pc
                    }
                    val progress = progressNow()
                    val found = withContext(Dispatchers.IO) { photos.find(settings, progress) }
                    val photo = round.next(found)
                    if (photo == null) {
                        val left = found.new.size + found.failed.size
                        if (left == 0) {
                            state.set(PhotoBackupStatus.UpToDate)
                            changes.receive()
                        } else {
                            state.set(PhotoBackupStatus.NotSaved(left))
                            // A new connection is worth an attempt at once, another photo is not.
                            withTimeoutOrNull(retryPause) { target.first { it !== pc } }
                                ?: withTimeoutOrNull(RECHECK) { changes.receive() }
                        }
                        delay(settle)
                        round = BackupRound()
                        continue
                    }
                    state.set(PhotoBackupStatus.Sending(found.new.size + found.failed.size))
                    val file = withContext(Dispatchers.IO) { photos.open(photo) }
                    val ending = file?.use { sender.send(it) }
                    Log.i(TAG, "Photo ${photo.id}: ${ending ?: "gone"}")
                    when (ending) {
                        Ending.DECLINED -> {
                            state.set(PhotoBackupStatus.RefusedByPc)
                            target.first { it !== pc }
                        }

                        // The PC went away; the photo is the next one again when it is back.
                        Ending.BROKEN -> {
                            Unit
                        }

                        else -> {
                            repository.saveProgress(round.after(progress, photo, ending))
                        }
                    }
                }
            }

        /** Where to go on; from the start time again when Android rebuilt its library. */
        private suspend fun progressNow(): PhotoBackupProgress {
            val stored = repository.progress.first()
            val version = photos.version()
            return if (stored.version == version) {
                stored
            } else {
                PhotoBackupProgress(version = version, lastAt = stored.lastAt)
            }
        }

        private companion object {
            const val TAG = "FenpoBackup"

            /** Room on the PC's disk does not announce itself. */
            val RECHECK = 1.hours
        }
    }

@Module
@InstallIn(SingletonComponent::class)
internal abstract class PhotoBackupModule {
    @Binds
    @IntoSet
    abstract fun feature(backup: PhotoBackup): PcFeature

    @Binds
    abstract fun photos(photos: MediaStoreNewPhotos): NewPhotos

    companion object {
        @Provides
        fun sender(transfers: TransferManager) = PhotoSender { transfers.backUp(it) }
    }
}
