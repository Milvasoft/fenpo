package com.fenpo.android.core.data

import com.fenpo.android.core.data.phonefolders.DataStorePhoneFoldersRepository
import com.fenpo.android.core.data.phonefolders.PhoneFolderSettings
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.test.runTest
import org.junit.Test
import kotlin.test.assertEquals

class PhoneFoldersRepositoryTest {
    private val repository = DataStorePhoneFoldersRepository(InMemoryPreferences())

    @Test
    fun keepsTheFoldersInTheOrderTheyWerePicked() =
        runTest {
            assertEquals(PhoneFolderSettings(), repository.settings.first())
            repository.add("content://a/tree/1")
            repository.add("content://a/tree/2")
            repository.add("content://a/tree/1")
            repository.setChanges(true)
            assertEquals(
                PhoneFolderSettings(listOf("content://a/tree/2", "content://a/tree/1"), changes = true),
                repository.settings.first(),
            )
            repository.remove("content://a/tree/1")
            repository.remove("content://a/tree/2")
            assertEquals(emptyList(), repository.settings.first().folders)
        }
}
