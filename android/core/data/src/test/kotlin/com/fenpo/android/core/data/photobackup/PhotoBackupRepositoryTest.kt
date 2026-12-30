package com.fenpo.android.core.data.photobackup

import com.fenpo.android.core.data.InMemoryPreferences
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.test.runTest
import org.junit.Test
import java.time.Instant
import kotlin.test.assertEquals

class PhotoBackupRepositoryTest {
    private val repository = DataStorePhotoBackupRepository(InMemoryPreferences())

    @Test
    fun keepsTheProgressInOrder() =
        runTest {
            val progress =
                PhotoBackupProgress(
                    version = "v1",
                    generation = 9,
                    done = listOf(3, 1),
                    failed = mapOf(8L to 0, 2L to 4),
                    lastAt = Instant.ofEpochMilli(5),
                )
            repository.saveProgress(progress)
            assertEquals(progress, repository.progress.first())
            assertEquals(
                listOf(8L, 2L),
                repository.progress
                    .first()
                    .failed.keys
                    .toList(),
            )
        }

    @Test
    fun turningItOnStartsAfresh() =
        runTest {
            repository.saveProgress(PhotoBackupProgress(version = "v1", generation = 9, failed = mapOf(8L to 1)))
            repository.setEnabled(true)
            assertEquals(PhotoBackupProgress(), repository.progress.first())
        }
}
