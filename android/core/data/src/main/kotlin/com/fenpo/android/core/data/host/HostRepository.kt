package com.fenpo.android.core.data.host

import android.util.Base64
import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.booleanPreferencesKey
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.intPreferencesKey
import androidx.datastore.preferences.core.stringPreferencesKey
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Another phone that was allowed to use this one.
 *
 * @property certificateSha256 Hex SHA-256 of its TLS certificate, which is what it is known by.
 */
data class HostGuest(
    val id: String,
    val name: String,
    val certificateSha256: String,
)

/**
 * This phone as something other phones use (DECISIONS #100).
 *
 * @property on Others can connect to it.
 * @property control They may also touch and type while they look at its screen.
 * @property port Where it listens; the same after a restart, as the others know it. 0 before the first time.
 */
data class HostSettings(
    val on: Boolean = false,
    val control: Boolean = false,
    val port: Int = 0,
    val guests: List<HostGuest> = emptyList(),
)

/** Settings > Use this phone from another one. Off until the user turns it on. */
interface HostRepository {
    val settings: Flow<HostSettings>

    suspend fun setOn(on: Boolean)

    suspend fun setControl(allowed: Boolean)

    suspend fun setPort(port: Int)

    /** Adds [guest], in place of one with the same id or certificate. */
    suspend fun add(guest: HostGuest)

    suspend fun remove(certificateSha256: String)
}

@Singleton
internal class DataStoreHostRepository
    @Inject
    constructor(
        private val dataStore: DataStore<Preferences>,
    ) : HostRepository {
        override val settings: Flow<HostSettings> =
            dataStore.data
                .map { HostSettings(it[ON] ?: false, it[CONTROL] ?: false, it[PORT] ?: 0, decode(it[GUESTS])) }
                .distinctUntilChanged()

        override suspend fun setOn(on: Boolean) {
            dataStore.edit { it[ON] = on }
        }

        override suspend fun setControl(allowed: Boolean) {
            dataStore.edit { it[CONTROL] = allowed }
        }

        override suspend fun setPort(port: Int) {
            dataStore.edit { it[PORT] = port }
        }

        override suspend fun add(guest: HostGuest) {
            dataStore.edit { prefs ->
                val others =
                    decode(prefs[GUESTS]).filter {
                        it.id != guest.id && it.certificateSha256 != guest.certificateSha256
                    }
                prefs[GUESTS] = encode(others + guest)
            }
        }

        override suspend fun remove(certificateSha256: String) {
            dataStore.edit { prefs ->
                prefs[GUESTS] = encode(decode(prefs[GUESTS]).filter { it.certificateSha256 != certificateSha256 })
            }
        }

        /** The names come from other phones, so each part is encoded. */
        private fun encode(guests: List<HostGuest>) =
            guests.joinToString("\n") { guest ->
                listOf(guest.id, guest.name, guest.certificateSha256).joinToString("|") {
                    Base64.encodeToString(it.toByteArray(), Base64.NO_WRAP)
                }
            }

        private fun decode(text: String?): List<HostGuest> =
            text.orEmpty().lines().mapNotNull { line ->
                val parts = line.split('|').takeIf { it.size == PARTS } ?: return@mapNotNull null
                val (id, name, certificate) = parts.map { String(Base64.decode(it, Base64.NO_WRAP)) }
                HostGuest(id, name, certificate)
            }

        private companion object {
            const val PARTS = 3
            val ON = booleanPreferencesKey("host_on")
            val CONTROL = booleanPreferencesKey("host_control")
            val PORT = intPreferencesKey("host_port")
            val GUESTS = stringPreferencesKey("host_guests")
        }
    }
