package com.fenpo.android.core.connection

import android.app.usage.StorageStatsManager
import android.content.Context
import android.os.Environment
import android.os.StatFs
import android.os.storage.StorageManager
import com.fenpo.protocol.v1.DeviceState
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.flow.flowOn
import java.io.IOException
import kotlin.math.abs
import kotlin.time.Duration.Companion.minutes

/**
 * How full the phone is.
 *
 * @property total The storage the phone is sold with, in bytes.
 * @property free What the user can still fill.
 */
internal data class PhoneStorage(
    val total: Long,
    val free: Long,
) {
    fun addTo(state: DeviceState): DeviceState = state.copy(storage_total = total, storage_free = free)

    companion object {
        private val LOOK_AGAIN = 1.minutes

        /** Something is always written on a phone; only this much is worth telling the PC. */
        private const val NOTICEABLE = 100_000_000L

        /** `null` while the phone does not say. Android has no signal for it, so Fenpo looks now and then. */
        fun changes(context: Context): Flow<PhoneStorage?> =
            flow {
                while (true) {
                    emit(read(context))
                    delay(LOOK_AGAIN)
                }
            }.flowOn(Dispatchers.IO).noticeable()

        /** Leaves out what differs little from the last one that came through. */
        fun Flow<PhoneStorage?>.noticeable(): Flow<PhoneStorage?> =
            distinctUntilChanged { before, now ->
                before == now ||
                    (
                        before != null && now != null && before.total == now.total &&
                            abs(before.free - now.free) < NOTICEABLE
                    )
            }

        /** @param sold The size on the box; the data partition alone is smaller. */
        fun of(
            sold: Long?,
            partition: Long,
            free: Long,
        ): PhoneStorage? {
            val total = maxOf(sold ?: 0, partition)
            return if (total > 0 && free >= 0) PhoneStorage(total, minOf(free, total)) else null
        }

        fun read(context: Context): PhoneStorage? {
            val data =
                try {
                    StatFs(Environment.getDataDirectory().path)
                } catch (_: IllegalArgumentException) {
                    return null
                }
            val sold =
                try {
                    context
                        .getSystemService(
                            StorageStatsManager::class.java,
                        )?.getTotalBytes(StorageManager.UUID_DEFAULT)
                } catch (_: IOException) {
                    null
                }
            return of(sold, data.totalBytes, data.availableBytes)
        }
    }
}
