package com.fenpo.android.core.connection.photos

import com.fenpo.android.core.connection.transfer.Ending
import com.fenpo.android.core.data.photobackup.PhotoBackupProgress
import java.time.Instant

/**
 * One round of the photo backup on one connection: which photo is next, and what a failure means.
 *
 * A failure alone says nothing about the photo: the PC's disk may be full or its backup drive away.
 * So the round goes on with the next photo and ends after [MAX_IN_A_ROW] failures without a success,
 * and then nothing counts. Once a later photo gets through, the PC does save photos, and the ones
 * that failed before it have an attempt counted. After [MAX_ATTEMPTS] of those a photo is left out.
 */
internal class BackupRound {
    private val tried = HashSet<Long>()

    /** Failed since the last success. */
    private val inARow = ArrayList<Long>()

    /**
     * Photos that failed in earlier rounds go first, but never so many that no new one gets its
     * turn: a few photos that cannot be sent at all must not end every round.
     *
     * @return `null` when the round is over.
     */
    fun next(found: FoundPhotos): NewPhoto? {
        if (inARow.size >= MAX_IN_A_ROW) return null
        val again = found.failed.firstOrNull { it.id !in tried }
        val fresh = found.new.firstOrNull { it.id !in tried }
        return if (inARow.size < MAX_IN_A_ROW - 1) again ?: fresh else fresh ?: again
    }

    /** What [progress] is after [photo] ended with [ending]; `null` means it is gone from the phone. */
    fun after(
        progress: PhotoBackupProgress,
        photo: NewPhoto,
        ending: Ending?,
        now: Instant = Instant.now(),
    ): PhotoBackupProgress =
        when (ending) {
            Ending.COMPLETED -> {
                progress.countFailures().handled(photo).copy(lastAt = now)
            }

            // The PC wrote nothing for this one, so it does not prove that the PC can.
            Ending.ALREADY_THERE -> {
                progress.handled(photo).copy(lastAt = now)
            }

            // Cancelled on the PC: not wanted. Gone from the phone: nothing to send.
            Ending.CANCELLED, null -> {
                progress.handled(photo)
            }

            Ending.FAILED -> {
                tried += photo.id
                inARow += photo.id
                val count = progress.failed[photo.id] ?: 0
                progress.reached(photo).copy(failed = progress.failed - photo.id + (photo.id to count))
            }

            Ending.DECLINED, Ending.BROKEN -> {
                progress
            }
        }

    private fun PhotoBackupProgress.countFailures(): PhotoBackupProgress {
        val counted = failed.mapValues { (id, count) -> if (id in inARow) count + 1 else count }
        inARow.clear()
        val (given, left) = counted.entries.partition { it.value >= MAX_ATTEMPTS }
        return copy(failed = left.associate { it.toPair() }, done = done + given.map { it.key })
    }

    private fun PhotoBackupProgress.handled(photo: NewPhoto) =
        reached(photo).let { it.copy(done = it.done + photo.id, failed = it.failed - photo.id) }

    /** The list of done photos gets shorter only here: those of one generation have to stay in it. */
    private fun PhotoBackupProgress.reached(photo: NewPhoto) =
        if (photo.generation > generation) {
            copy(generation = photo.generation, done = done.takeLast(MAX_DONE))
        } else {
            this
        }

    companion object {
        const val MAX_IN_A_ROW = 3
        const val MAX_ATTEMPTS = 5
        const val MAX_DONE = 500
    }
}
