package com.fenpo.android.core.designsystem.component

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Brush
import com.fenpo.android.core.designsystem.theme.FenpoTheme

/** The page behind every screen: a soft gradient from corner to corner, under see-through content. */
@Composable
fun FenpoBackdrop(
    modifier: Modifier = Modifier,
    content: @Composable BoxScope.() -> Unit,
) {
    Surface(modifier = modifier, color = MaterialTheme.colorScheme.surface) {
        Box(
            modifier = Modifier.fillMaxSize().background(Brush.linearGradient(FenpoTheme.extendedColors.backdrop)),
            content = content,
        )
    }
}
