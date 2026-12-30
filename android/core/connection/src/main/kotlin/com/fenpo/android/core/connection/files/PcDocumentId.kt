package com.fenpo.android.core.connection.files

/**
 * What other apps know a file on a PC by: the PC's number in the phone's list and the path. An app that kept
 * the id of a file on one PC does not get, change or delete the one with the same path on another. The PC
 * paired first has no number in its ids, as they were when there could be one only.
 *
 * @property pc `PairedPc.number`.
 * @property path As in files.proto; "" for the shared folders.
 */
internal data class PcDocumentId(
    val pc: Int,
    val path: String,
) {
    override fun toString(): String = "$PREFIX${if (pc == 0) "" else pc.toString()}$END$path"

    companion object {
        private const val PREFIX = "pc"
        private const val END = ":"

        /** `null` for something else. */
        fun of(text: String): PcDocumentId? {
            if (!text.startsWith(PREFIX) || END !in text) return null
            val number = text.substringBefore(END).removePrefix(PREFIX)
            val pc = if (number.isEmpty()) 0 else number.toIntOrNull()?.takeIf { it > 0 } ?: return null
            return PcDocumentId(pc, text.substringAfter(END))
        }
    }
}
