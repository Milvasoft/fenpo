package com.fenpo.android.feature.remote.pcscreen

import com.fenpo.android.feature.remote.pcscreen.PcScreenViewModel.Companion.monitorsOf
import com.fenpo.protocol.v1.PcMonitor
import com.fenpo.protocol.v1.PcScreenStatus
import org.junit.Test
import kotlin.test.assertEquals

class PcScreenStatusTest {
    private fun notch(
        monitor: PcMonitor,
        phone: Boolean = false,
    ) = monitorsOf(PcScreenStatus(monitors = listOf(monitor)), phone).single().let { it.notchX to it.notchY }

    @Test
    fun `a notch is as long as a browser on the PC makes it`() {
        val (across, down) = notch(PcMonitor(number = 1, width = 2560, height = 1440, scale = 150))
        assertEquals(150f / 2560, across, 0.0001f)
        assertEquals(150f / 1440, down, 0.0001f)
    }

    @Test
    fun `a PC that does not say its scale gets the usual one`() {
        assertEquals(125f / 1080, notch(PcMonitor(number = 1, width = 1920, height = 1080)).second, 0.0001f)
    }

    @Test
    fun `a phone scrolls as far as the finger goes`() {
        val (across, down) = notch(PcMonitor(number = 1, width = 1080, height = 2400), phone = true)
        assertEquals(0.18f, across, 0.0001f)
        assertEquals(0.081f, down, 0.0001f)
    }

    @Test
    fun `a monitor without a size does not stop scrolling`() {
        assertEquals(0.1f to 0.1f, notch(PcMonitor(number = 1)))
    }
}
