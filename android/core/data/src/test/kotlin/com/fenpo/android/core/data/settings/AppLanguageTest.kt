package com.fenpo.android.core.data.settings

import org.junit.Assert.assertEquals
import org.junit.Test

class AppLanguageTest {
    @Test
    fun `finds the choice whatever the country`() {
        assertEquals(AppLanguage.PORTUGUESE, AppCompatLanguageController.of("pt"))
        assertEquals(AppLanguage.GERMAN, AppCompatLanguageController.of("de"))
        assertEquals(AppLanguage.TURKISH, AppCompatLanguageController.of("tr"))
    }

    @Test
    fun `a language Fenpo does not have is the system's`() {
        assertEquals(AppLanguage.SYSTEM, AppCompatLanguageController.of("ja"))
        assertEquals(AppLanguage.SYSTEM, AppCompatLanguageController.of(null))
    }
}
