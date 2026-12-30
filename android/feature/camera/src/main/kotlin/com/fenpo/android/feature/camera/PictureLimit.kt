package com.fenpo.android.feature.camera

/** Why the PC gets a smaller picture than somebody asked for. */
enum class PictureNotice {
    NONE,

    /** The phone is too hot for 4K now. */
    HOT,

    /** The camera or the encoder said it can do 4K and then could not. */
    FAILED,
}

/**
 * How high the webcam's picture may be now: 4K only where the lens and the encoder take it, while the phone
 * is not too hot, and not again in a stream in which it failed. Pure.
 */
internal class PictureLimit {
    /** The camera in use and the encoder can do 4K. */
    var supported = false

    private var hot = false
    private var failed = false

    val max: Int get() = if (supported && !hot && !failed) UHD else FULL_HD

    /** The height to stream when [wanted] is asked for; anything but 4K is the ordinary picture. */
    fun pick(wanted: Int): Int = if (wanted >= UHD) max else FULL_HD

    /** What to tell somebody who asked for [wanted]. That a camera never had 4K is no news. */
    fun notice(wanted: Int): PictureNotice =
        when {
            wanted < UHD || !supported -> PictureNotice.NONE
            failed -> PictureNotice.FAILED
            hot -> PictureNotice.HOT
            else -> PictureNotice.NONE
        }

    fun fail() {
        failed = true
    }

    /**
     * Android's thermal status changed. From "severe" on 4K has to stop; it may come back only well below, so
     * that the picture does not go back and forth.
     *
     * @return `true` when that changed what is allowed.
     */
    fun onThermalStatus(status: Int): Boolean {
        val before = hot
        hot = if (hot) status > COOL else status >= SEVERE
        return hot != before
    }

    companion object {
        const val UHD = 2160
        const val UHD_WIDTH = 3840
        const val FULL_HD = 1080

        /** `PowerManager.THERMAL_STATUS_LIGHT` and `THERMAL_STATUS_SEVERE`. */
        private const val COOL = 1
        private const val SEVERE = 3
    }
}
