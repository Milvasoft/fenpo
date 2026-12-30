package com.fenpo.android.core.connection.photos

import com.fenpo.android.core.connection.transfer.Ending
import com.fenpo.android.core.data.photobackup.PhotoBackupProgress
import org.junit.Test
import java.time.Instant
import kotlin.test.assertEquals

class BackupRoundTest {
    private val now = Instant.ofEpochSecond(1_800_000_000)
    private var progress = PhotoBackupProgress()

    private fun photo(
        id: Long,
        generation: Long = id,
    ) = NewPhoto(id, generation, video = false, Instant.EPOCH)

    /** Runs one round over [all] and returns what was tried. */
    private fun round(
        vararg all: Long,
        ending: (Long) -> Ending?,
    ): List<Long> {
        val round = BackupRound()
        val tried = mutableListOf<Long>()
        while (true) {
            val new = all.filter { it !in progress.done && it !in progress.failed }.map(::photo)
            val photo = round.next(FoundPhotos(new, progress.failed.keys.map(::photo))) ?: return tried
            tried += photo.id
            progress = round.after(progress, photo, ending(photo.id), now)
        }
    }

    @Test
    fun threeFailuresInARowEndTheRoundAndCountNothing() {
        repeat(20) { assertEquals(3, round(1, 2, 3, 4, 5, 6) { Ending.FAILED }.size) }
        assertEquals(setOf(0), progress.failed.values.toSet())
        assertEquals(emptyList(), progress.done)
        assertEquals((1L..6L).toSet(), round(1, 2, 3, 4, 5, 6) { Ending.COMPLETED }.toSet())
        assertEquals((1L..6L).toSet(), progress.done.toSet())
        assertEquals(emptyMap(), progress.failed)
    }

    @Test
    fun aLaterSuccessCountsOneAttemptForThoseBeforeIt() {
        assertEquals(listOf(1L, 2L, 3L, 4L), round(1, 2, 3, 4) { if (it == 3L) Ending.COMPLETED else Ending.FAILED })
        assertEquals(mapOf(1L to 1, 2L to 1, 4L to 0), progress.failed)
        assertEquals(listOf(3L), progress.done)
        assertEquals(4, progress.generation)
    }

    @Test
    fun aLoneFailingPhotoIsNeverLeftOut() {
        repeat(20) { assertEquals(listOf(1L), round(1) { Ending.FAILED }) }
        assertEquals(mapOf(1L to 0), progress.failed)
    }

    @Test
    fun fiveCountedAttemptsLeaveAPhotoOut() {
        for (id in 2L..5L) round(1, id) { if (it == 1L) Ending.FAILED else Ending.COMPLETED }
        assertEquals(mapOf(1L to 4), progress.failed)
        round(1, 6) { if (it == 1L) Ending.FAILED else Ending.COMPLETED }
        assertEquals(emptyMap(), progress.failed)
        assertEquals(emptyList(), round(1) { Ending.COMPLETED })
    }

    @Test
    fun photosThatCannotBeSentDoNotKeepTheOthersWaiting() {
        val bad = setOf(1L, 2L, 3L, 4L)
        // Each round reaches one more photo, also when all before it fail.
        repeat(3) { round(1, 2, 3, 4, 5, 6) { if (it in bad) Ending.FAILED else Ending.COMPLETED } }
        assertEquals(listOf(5L, 6L), progress.done.filter { it > 4 })
    }

    @Test
    fun whatThePcHasAlreadyProvesNothing() {
        assertEquals(
            listOf(1L, 2L, 3L, 4L),
            round(1, 2, 3, 4, 5) {
                if (it ==
                    2L
                ) {
                    Ending.ALREADY_THERE
                } else {
                    Ending.FAILED
                }
            },
        )
        assertEquals(mapOf(1L to 0, 3L to 0, 4L to 0), progress.failed)
        assertEquals(now, progress.lastAt)
    }

    @Test
    fun theListOfDonePhotosKeepsAWholeGeneration() {
        val round = BackupRound()
        for (id in 1L..700L) progress = round.after(progress, photo(id, generation = 7), Ending.COMPLETED, now)
        assertEquals(700, progress.done.size)
        progress = round.after(progress, photo(701, generation = 8), null, now)
        assertEquals(BackupRound.MAX_DONE + 1, progress.done.size)
        assertEquals(701, progress.done.last())
    }
}
