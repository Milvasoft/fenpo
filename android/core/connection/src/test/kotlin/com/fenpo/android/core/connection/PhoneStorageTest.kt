package com.fenpo.android.core.connection

import com.fenpo.android.core.connection.PhoneStorage.Companion.noticeable
import com.fenpo.protocol.v1.DeviceState
import kotlinx.coroutines.flow.flowOf
import kotlinx.coroutines.flow.toList
import kotlinx.coroutines.test.runTest
import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

class PhoneStorageTest {
    private val megabyte = 1_000_000L
    private val sold = 128_000 * megabyte

    @Test
    fun saysTheSizeOnTheBoxWhereAndroidKnowsIt() {
        val partition = 110_000 * megabyte
        assertEquals(PhoneStorage(sold, 5), PhoneStorage.of(sold, partition, 5))
        assertEquals(PhoneStorage(partition, 5), PhoneStorage.of(null, partition, 5))
        assertEquals(PhoneStorage(10, 10), PhoneStorage.of(10, 10, 99), "Never more free than there is")
        assertNull(PhoneStorage.of(null, 0, 0))
        assertNull(PhoneStorage.of(sold, partition, -1))
    }

    @Test
    fun onlyWhatIsWorthTellingGoesOut() =
        runTest {
            fun free(megabytes: Long) = PhoneStorage(sold, megabytes * megabyte)
            // Small steps add up: 950 is little less than 1000, 899 is not.
            val seen = flowOf(null, free(1000), free(950), free(901), free(899), free(990), free(1010)).noticeable()
            assertEquals(listOf(null, free(1000), free(899), free(1010)), seen.toList())
        }

    @Test
    fun goesWithTheRestOfTheState() {
        assertEquals(
            DeviceState(battery_percent = 5, storage_total = 200, storage_free = 20),
            PhoneStorage(200, 20).addTo(DeviceState(battery_percent = 5)),
        )
    }
}
