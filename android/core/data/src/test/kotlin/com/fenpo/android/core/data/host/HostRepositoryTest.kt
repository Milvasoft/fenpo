package com.fenpo.android.core.data.host

import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.data.InMemoryPreferences
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.test.runTest
import org.junit.Test
import org.junit.runner.RunWith
import kotlin.test.assertEquals
import kotlin.test.assertFalse

@RunWith(AndroidJUnit4::class)
class HostRepositoryTest {
    private val repository = DataStoreHostRepository(InMemoryPreferences())
    private val tablet = HostGuest("t", "Tab | P12\nİkinci", "aa")

    @Test
    fun isOffUntilItIsTurnedOn() =
        runTest {
            val first = repository.settings.first()
            assertFalse(first.on)
            assertFalse(first.control)
        }

    @Test
    fun keepsWhoWasLetIn() =
        runTest {
            val phone = HostGuest("p", "Pixel", "bb")
            repository.add(tablet)
            repository.add(phone)
            assertEquals(listOf(tablet, phone), repository.settings.first().guests)
            // The same phone after a new installation has another key.
            repository.add(tablet.copy(certificateSha256 = "cc"))
            assertEquals(
                listOf("bb", "cc"),
                repository.settings
                    .first()
                    .guests
                    .map { it.certificateSha256 },
            )
            repository.remove("bb")
            assertEquals(
                listOf("t"),
                repository.settings
                    .first()
                    .guests
                    .map { it.id },
            )
        }
}
