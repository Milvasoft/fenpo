package com.fenpo.android.core.connection

import android.app.ActivityManager

/** Whether one of Fenpo's screens is in front: only then may it open another one or use the microphone. */
fun isFenpoInFront(): Boolean {
    val state = ActivityManager.RunningAppProcessInfo()
    ActivityManager.getMyMemoryState(state)
    return state.importance == ActivityManager.RunningAppProcessInfo.IMPORTANCE_FOREGROUND
}
