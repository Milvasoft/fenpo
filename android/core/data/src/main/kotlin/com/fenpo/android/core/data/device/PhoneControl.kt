package com.fenpo.android.core.data.device

import kotlinx.coroutines.flow.MutableStateFlow
import javax.inject.Inject
import javax.inject.Singleton

/** Whether the PC can use this phone now, which is while Fenpo's accessibility service is on; that sets it. */
@Singleton
class PhoneControl
    @Inject
    constructor() {
        val available = MutableStateFlow(false)
    }
