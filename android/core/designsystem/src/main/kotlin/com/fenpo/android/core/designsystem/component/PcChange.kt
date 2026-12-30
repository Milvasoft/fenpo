package com.fenpo.android.core.designsystem.component

import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.res.stringResource
import com.fenpo.android.core.designsystem.R

/** One of the paired PCs to choose from. */
data class PcChoice(
    val id: String,
    val name: String,
    val inUse: Boolean,
)

/** What a tap on a PC does: [onUse], after a question while a transfer with the other one is running. */
@Composable
fun rememberPcChange(
    transferring: Boolean,
    onUse: (String) -> Unit,
): (PcChoice) -> Unit {
    var asked by remember { mutableStateOf<PcChoice?>(null) }
    asked?.let { pc ->
        PcChangeDialog(
            pcName = pc.name,
            onDismiss = { asked = null },
            onChange = {
                asked = null
                onUse(pc.id)
            },
        )
    }
    return { pc ->
        when {
            pc.inUse -> Unit
            transferring -> asked = pc
            else -> onUse(pc.id)
        }
    }
}

@Composable
fun PcChangeDialog(
    pcName: String,
    onDismiss: () -> Unit,
    onChange: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.pc_change_title, pcName)) },
        text = { Text(stringResource(R.string.pc_change_text)) },
        confirmButton = { TextButton(onClick = onChange) { Text(stringResource(R.string.pc_change_confirm)) } },
        dismissButton = { TextButton(onClick = onDismiss) { Text(stringResource(R.string.pc_change_cancel)) } },
    )
}
