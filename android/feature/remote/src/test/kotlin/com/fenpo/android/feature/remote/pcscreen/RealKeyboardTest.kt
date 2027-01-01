package com.fenpo.android.feature.remote.pcscreen

import android.view.KeyCharacterMap
import android.view.KeyEvent
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.protocol.v1.PcKey
import com.fenpo.protocol.v1.PcKeyCode
import com.fenpo.protocol.v1.PcKeyPhase
import org.junit.Test
import org.junit.runner.RunWith
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

@RunWith(AndroidJUnit4::class)
class RealKeyboardTest {
    private val sent = mutableListOf<Any>()
    private val keyboard = RealKeyboard({ sent += it }, { sent += it })

    private fun down(key: PcKey) = key.copy(phase = PcKeyPhase.PC_KEY_PHASE_DOWN)

    private fun up(key: PcKey) = key.copy(phase = PcKeyPhase.PC_KEY_PHASE_UP)

    private fun tap(stroke: KeyStroke) {
        assertTrue(keyboard.take(stroke))
        assertTrue(keyboard.take(stroke.copy(down = false)))
    }

    private fun letter(
        code: Int,
        char: Char,
    ) = KeyStroke(code, written = char.code)

    @Test
    fun charactersAreTextAsThisLayoutWritesThem() {
        tap(letter(KeyEvent.KEYCODE_A, 'a'))
        tap(letter(KeyEvent.KEYCODE_SEMICOLON, 'ş'))
        tap(KeyStroke(KeyEvent.KEYCODE_Q, written = '@'.code, plain = 'q'.code, altGr = true))
        assertEquals(listOf<Any>("a", "ş", "@"), sent)
    }

    @Test
    fun aHeldKeyGoesDownAgainAndUpOnce() {
        val left = PcKey(code = PcKeyCode.PC_KEY_CODE_LEFT)
        val stroke = KeyStroke(KeyEvent.KEYCODE_DPAD_LEFT)
        keyboard.take(stroke)
        keyboard.take(stroke)
        keyboard.take(stroke.copy(down = false))
        assertEquals(listOf<Any>(down(left), down(left), up(left)), sent)
    }

    @Test
    fun aCombinationHoldsItsKeysOnThePc() {
        val control = PcKey(virtual_key = 0x11)
        val c = PcKey(virtual_key = 0x43)
        val ctrl = KeyStroke(KeyEvent.KEYCODE_CTRL_LEFT, ctrl = true)
        keyboard.take(ctrl)
        tap(KeyStroke(KeyEvent.KEYCODE_C, written = 0, plain = 'c'.code, ctrl = true))
        keyboard.take(ctrl.copy(down = false, ctrl = false))
        assertEquals(listOf<Any>(down(control), down(c), up(c), up(control)), sent)
    }

    @Test
    fun combinationsGoByTheSignOnTheKeyThenByItsPlace() {
        fun pressed(
            code: Int,
            plain: Char,
        ): Int {
            sent.clear()
            tap(KeyStroke(code, written = 0, plain = plain.code, ctrl = true))
            return (sent.first() as PcKey).virtual_key
        }
        // French: A lies where Q is elsewhere. Turkish: both i's. Signs by their name, then by their place.
        assertEquals('A'.code, pressed(KeyEvent.KEYCODE_Q, 'a'))
        assertEquals('I'.code, pressed(KeyEvent.KEYCODE_I, 'ı'))
        assertEquals(0xBB, pressed(KeyEvent.KEYCODE_MINUS, '+'))
        assertEquals(0xBA, pressed(KeyEvent.KEYCODE_SEMICOLON, 'ş'))
        assertEquals('1'.code, pressed(KeyEvent.KEYCODE_1, '&'))
    }

    @Test
    fun theRightAltIsNotHeldOnThePc() {
        tap(KeyStroke(KeyEvent.KEYCODE_ALT_RIGHT, altGr = true))
        assertEquals(emptyList<Any>(), sent)
        tap(KeyStroke(KeyEvent.KEYCODE_F4, altGr = true))
        assertEquals(listOf<Any>(PcKey(virtual_key = 0x73, alt = true)), sent)
    }

    @Test
    fun anAccentWaitsForItsLetter() {
        val accent = KeyStroke(KeyEvent.KEYCODE_3, written = '^'.code or KeyCharacterMap.COMBINING_ACCENT)
        tap(accent)
        assertEquals(emptyList<Any>(), sent)
        tap(letter(KeyEvent.KEYCODE_A, 'a'))
        tap(accent)
        tap(letter(KeyEvent.KEYCODE_SPACE, ' '))
        tap(accent)
        tap(letter(KeyEvent.KEYCODE_K, 'k'))
        assertEquals(listOf<Any>("â", "^", "^k"), sent)
    }

    @Test
    fun theNumberPadWritesOrMoves() {
        tap(letter(KeyEvent.KEYCODE_NUMPAD_4, '4'))
        tap(KeyStroke(KeyEvent.KEYCODE_NUMPAD_4))
        val left = PcKey(code = PcKeyCode.PC_KEY_CODE_LEFT)
        assertEquals(listOf<Any>("4", down(left), up(left)), sent)
    }

    @Test
    fun androidKeepsItsOwnKeys() {
        listOf(KeyEvent.KEYCODE_VOLUME_UP, KeyEvent.KEYCODE_BACK, KeyEvent.KEYCODE_CAPS_LOCK).forEach {
            assertFalse(keyboard.take(KeyStroke(it)))
            assertFalse(keyboard.take(KeyStroke(it, down = false)))
        }
        assertTrue(keyboard.take(KeyStroke(KeyEvent.KEYCODE_BACK, mouse = true)), "A button at the mouse's side")
    }

    @Test
    fun nothingStaysDown() {
        keyboard.take(KeyStroke(KeyEvent.KEYCODE_SHIFT_LEFT, shift = true))
        keyboard.take(KeyStroke(KeyEvent.KEYCODE_TAB, shift = true))
        sent.clear()
        keyboard.letGo()
        assertEquals(
            listOf<Any>(up(PcKey(code = PcKeyCode.PC_KEY_CODE_TAB)), up(PcKey(virtual_key = 0x10))),
            sent,
        )
        assertFalse(keyboard.take(KeyStroke(KeyEvent.KEYCODE_TAB, down = false)))
    }

    @Test
    fun aPhoneTakesACombinationAsOneKey() {
        keyboard.take(KeyStroke(KeyEvent.KEYCODE_CTRL_LEFT, ctrl = true), phone = true)
        val v = KeyStroke(KeyEvent.KEYCODE_V, written = 0, plain = 'v'.code, ctrl = true)
        keyboard.take(v, phone = true)
        keyboard.take(v.copy(down = false), phone = true)
        assertEquals(listOf<Any>(PcKey(virtual_key = 0x56, ctrl = true)), sent)
    }
}
