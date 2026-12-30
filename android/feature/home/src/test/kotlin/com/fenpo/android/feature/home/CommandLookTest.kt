package com.fenpo.android.feature.home

import com.fenpo.android.core.designsystem.component.IconTone
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.fenpo.protocol.v1.PcCommand
import org.junit.Test
import kotlin.test.assertEquals

class CommandLookTest {
    @Test
    fun aNameFromLaterGetsAPlainIcon() {
        assertEquals(FenpoIcons.Moon, PcCommand(icon = "moon").iconRes())
        assertEquals(FenpoIcons.Play, PcCommand(icon = "rocket").iconRes())
        assertEquals(FenpoIcons.Play, PcCommand().iconRes())
    }

    @Test
    fun aCommandWithoutAColourKeepsTheOneItGot() {
        assertEquals(IconTone.BLOOM, PcCommand(color = 1).tone())
        assertEquals(IconTone.AMBER, PcCommand(color = 8).tone())
        val plain = PcCommand(id = "a7f3")
        assertEquals(plain.tone(), plain.copy(name = "Other", color = 99).tone())
        assertEquals(plain.tone(), plain.copy(color = -4).tone())
    }

    @Test
    fun everyIconOfTheListIsKnown() {
        val names =
            "terminal stop folder globe music volume mic screen lock moon power camera game mail chat code " +
                "print star home light keyboard"
        val icons = names.split(" ").map { PcCommand(icon = it).iconRes() }
        assertEquals(icons.size, icons.toSet().size)
        assertEquals(false, FenpoIcons.Play in icons)
    }
}
