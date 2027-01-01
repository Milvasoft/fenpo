package com.fenpo.android.feature.remote

import com.fenpo.android.feature.remote.pcscreen.MonitorChoice
import com.fenpo.android.feature.remote.pcscreen.PcScreenPhase
import com.fenpo.android.feature.remote.pcscreen.PcScreenViewModel.Companion.fpsFor
import com.fenpo.android.feature.remote.pcscreen.PcScreenViewModel.Companion.monitorsOf
import com.fenpo.android.feature.remote.pcscreen.PcScreenViewModel.Companion.phaseOf
import com.fenpo.android.feature.remote.pcscreen.PcScreenViewModel.Companion.smoothestOf
import com.fenpo.android.feature.remote.pcscreen.PcScreenViewModel.Companion.startOf
import com.fenpo.android.feature.remote.pcscreen.PcScreenViewModel.Companion.usable
import com.fenpo.protocol.v1.PcMonitor
import com.fenpo.protocol.v1.PcScreenState
import com.fenpo.protocol.v1.PcScreenStatus
import com.fenpo.protocol.v1.VideoFormat
import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class PcScreenStatusTest {
    @Test
    fun aRefusalSaysWhy() {
        assertEquals(PcScreenPhase.LOCKED, phaseOf(PcScreenState.PC_SCREEN_STATE_LOCKED))
        assertEquals(PcScreenPhase.NOT_ALLOWED, phaseOf(PcScreenState.PC_SCREEN_STATE_NOT_ALLOWED))
        assertEquals(PcScreenPhase.ENDED, phaseOf(PcScreenState.PC_SCREEN_STATE_STOPPED))
        assertEquals(PcScreenPhase.FAILED, phaseOf(PcScreenState.PC_SCREEN_STATE_UNSPECIFIED))
    }

    @Test
    fun aSecondScreenThatDoesNotComeHasItsOwnWords() {
        assertEquals(PcScreenPhase.NO_EXTRA, phaseOf(PcScreenState.PC_SCREEN_STATE_FAILED, extra = true))
        assertEquals(PcScreenPhase.LOCKED, phaseOf(PcScreenState.PC_SCREEN_STATE_LOCKED, extra = true))
        assertEquals(PcScreenPhase.NOT_ALLOWED, phaseOf(PcScreenState.PC_SCREEN_STATE_NOT_ALLOWED, extra = true))
    }

    @Test
    fun asksForAsManyPicturesAsTheDisplayShows() {
        assertEquals(listOf(60, 60, 90, 120, 120), listOf(0f, 59.94f, 90f, 120.0001f, 144f).map(::fpsFor))
        assertEquals(90, startOf(1920, 1920, fps = 90).max?.fps)
        assertEquals(0, startOf(1920, 1920).max?.bitrate_kbps)
    }

    @Test
    fun onlySizesInReasonAreDecoded() {
        assertTrue(VideoFormat(width = 1920, height = 1080).usable())
        assertTrue(VideoFormat(width = 1080, height = 1920).usable())
        assertFalse(VideoFormat(width = 0, height = 1080).usable())
        assertFalse(VideoFormat(width = 100_000, height = 1080).usable())
        assertFalse(VideoFormat(width = -1, height = 1080).usable())
    }

    @Test
    fun monitorsAreCleanedUp() {
        val many = List(40) { PcMonitor(number = it + 1, name = "x".repeat(200)) }
        val list = monitorsOf(PcScreenStatus(monitors = many))
        assertEquals(16, list.size)
        assertEquals(40, list.first().name.length)
        assertEquals(
            listOf(MonitorChoice(2, "DELL")),
            monitorsOf(
                PcScreenStatus(
                    monitors = listOf(PcMonitor(), PcMonitor(number = 2, name = "DE\nLL "), PcMonitor(number = 2)),
                ),
            ),
        )
    }

    @Test
    fun `the display goes as fast as the PC sends and no faster`() {
        assertEquals(120.0001f, smoothestOf(listOf(60f, 144f, 120.0001f, 30f)))
        assertEquals(119.88f, smoothestOf(listOf(59.94f, 119.88f)))
        assertEquals(90f, smoothestOf(listOf(60f, 90f)))
        assertEquals(144f, smoothestOf(listOf(60f, 144f)))
        assertEquals(null, smoothestOf(emptyList()))
    }
}
