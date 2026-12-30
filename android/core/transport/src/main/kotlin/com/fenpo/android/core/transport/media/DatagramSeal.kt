package com.fenpo.android.core.transport.media

import com.fenpo.protocol.v1.MediaDatagram
import java.io.IOException
import java.nio.ByteBuffer
import java.security.GeneralSecurityException
import javax.crypto.Cipher
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec

/**
 * Seals the datagrams of one media connection (protocol/README "Pictures as datagrams"):
 * `number (8) || ciphertext || tag (16)`. Its key must never be given to a second one of the same side.
 *
 * @param self This side; the phone, but for tests.
 */
public class DatagramSeal(
    key: ByteArray,
    private val self: Side = Side.PHONE,
) {
    /** The first nonce byte, as on the BLE channel. */
    public enum class Side(
        internal val id: Byte,
    ) {
        PHONE(0x01),
        PC(0x02),
    }

    /** What came, with its number. */
    public class Opened(
        public val number: Long,
        public val message: MediaDatagram,
    )

    private val key = SecretKeySpec(key.also { require(it.size == KEY_BYTES) { "Key of ${it.size} bytes" } }, "AES")
    private val other = if (self == Side.PC) Side.PHONE else Side.PC
    private val cipher = Cipher.getInstance(TRANSFORMATION)
    private var last = 0L

    /** Seals [message] under the next number. */
    public fun seal(message: MediaDatagram): ByteArray {
        val number = ++last
        cipher.init(Cipher.ENCRYPT_MODE, key, GCMParameterSpec(TAG_BITS, nonce(self, number)))
        cipher.updateAAD(AAD)
        val sealed = cipher.doFinal(MediaDatagram.ADAPTER.encode(message))
        return ByteBuffer
            .allocate(NUMBER_BYTES + sealed.size)
            .putLong(number)
            .put(sealed)
            .array()
    }

    /** Opens the first [length] bytes, or returns `null` when they are not a message of the other side. */
    public fun open(
        datagram: ByteArray,
        length: Int = datagram.size,
    ): Opened? {
        if (length < NUMBER_BYTES + TAG_BITS / 8) return null
        val number = ByteBuffer.wrap(datagram).long
        return try {
            cipher.init(Cipher.DECRYPT_MODE, key, GCMParameterSpec(TAG_BITS, nonce(other, number)))
            cipher.updateAAD(AAD)
            val plain = cipher.doFinal(datagram, NUMBER_BYTES, length - NUMBER_BYTES)
            Opened(number, MediaDatagram.ADAPTER.decode(plain))
        } catch (_: GeneralSecurityException) {
            null
        } catch (_: IOException) {
            null
        }
    }

    private fun nonce(
        side: Side,
        number: Long,
    ): ByteArray =
        ByteBuffer
            .allocate(NONCE_BYTES)
            .put(side.id)
            .put(ByteArray(3))
            .putLong(number)
            .array()

    public companion object {
        /** Size of `MediaDatagrams.key`. */
        public const val KEY_BYTES: Int = 32

        private const val TRANSFORMATION = "AES/GCM/NoPadding"
        private const val TAG_BITS = 128
        private const val NONCE_BYTES = 12
        private const val NUMBER_BYTES = 8
        private val AAD = "fenpo-media-v1".toByteArray(Charsets.US_ASCII)
    }
}
