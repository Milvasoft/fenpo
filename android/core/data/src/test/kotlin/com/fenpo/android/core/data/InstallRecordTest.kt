package com.fenpo.android.core.data

import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.stringPreferencesKey
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.data.entitlements.DataStoreInstallRecord
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.test.runTest
import org.junit.Test
import org.junit.runner.RunWith
import kotlin.test.assertFalse
import kotlin.test.assertTrue

@RunWith(AndroidJUnit4::class)
class InstallRecordTest {
    private val store = InMemoryPreferences()
    private val record = DataStoreInstallRecord(ApplicationProvider.getApplicationContext(), store)

    @Test
    fun aNewInstallHasNoNews() =
        runTest {
            assertFalse(record.hasNews.first())
            record.recordFirstRun()
            assertFalse(record.hasNews.first())
        }

    @Test
    fun anUpdateHasNewsUntilItIsRead() =
        runTest {
            // As the version before this one left it.
            store.edit { it[stringPreferencesKey("first_version")] = "1.0.4" }
            record.recordFirstRun()
            assertTrue(record.hasNews.first())
            record.markNewsRead()
            assertFalse(record.hasNews.first())
        }
}
