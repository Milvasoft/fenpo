package com.fenpo.android.core.data.permissions

import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

class AutoStartTest {
    @Test
    fun namesTheBrandOfPhonesWithTheirOwnSwitch() {
        assertEquals("Redmi", AutoStart.brandOf(manufacturer = "Xiaomi", brand = "Redmi"))
        assertEquals("Huawei", AutoStart.brandOf(manufacturer = "HUAWEI", brand = "HUAWEI"))
        assertEquals("OPPO", AutoStart.brandOf(manufacturer = "OPPO", brand = "unknown"))
    }

    @Test
    fun staysAwayFromOtherPhones() {
        assertNull(AutoStart.brandOf(manufacturer = "samsung", brand = "samsung"))
        assertNull(AutoStart.brandOf(manufacturer = "Google", brand = "google"))
    }
}
