package com.fenpo.android.feature.settings

import android.content.ActivityNotFoundException
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.unit.dp
import androidx.hilt.lifecycle.viewmodel.compose.hiltViewModel
import androidx.lifecycle.ViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewModelScope
import androidx.navigation3.runtime.NavKey
import com.fenpo.android.core.connection.DiagnosticReport
import com.fenpo.android.core.designsystem.component.FenpoCard
import com.fenpo.android.core.designsystem.component.FenpoSubTopBar
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.serialization.Serializable
import javax.inject.Inject

/** Navigation key of "Problem report". */
@Serializable
data object ProblemReportKey : NavKey

@HiltViewModel
class ProblemReportViewModel
    @Inject
    constructor(
        report: DiagnosticReport,
    ) : ViewModel() {
        private val _text = MutableStateFlow("")

        /** The report as it was when the screen opened. */
        val text: StateFlow<String> = _text.asStateFlow()

        init {
            viewModelScope.launch { _text.value = report.text() }
        }
    }

/** "Problem report" with its view model. */
@Composable
fun ProblemReportRoute(
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
    viewModel: ProblemReportViewModel = hiltViewModel(),
) {
    val text by viewModel.text.collectAsStateWithLifecycle()
    val context = LocalContext.current
    val resources = LocalResources.current
    ProblemReportScreen(
        text = text,
        onBack = onBack,
        onShare = { context.share(text) },
        onCopy = {
            context
                .getSystemService(ClipboardManager::class.java)
                .setPrimaryClip(ClipData.newPlainText(resources.getString(R.string.report_title), text))
        },
        modifier = modifier,
    )
}

/**
 * The report for whoever helps with a problem. The user sees all of it before sharing; Fenpo sends
 * it nowhere by itself.
 */
@Composable
fun ProblemReportScreen(
    text: String,
    onBack: () -> Unit,
    onShare: () -> Unit,
    onCopy: () -> Unit,
    modifier: Modifier = Modifier,
) {
    Column(modifier = modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
        FenpoSubTopBar(title = stringResource(R.string.report_title), onBack = onBack)
        Text(
            text = stringResource(R.string.report_text),
            modifier = Modifier.padding(horizontal = 16.dp),
            style = MaterialTheme.typography.bodyMedium,
        )
        Row(modifier = Modifier.padding(16.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Button(onClick = onShare, enabled = text.isNotEmpty()) { Text(stringResource(R.string.report_share)) }
            FilledTonalButton(onClick = onCopy, enabled = text.isNotEmpty()) {
                Text(stringResource(R.string.report_copy))
            }
        }
        FenpoCard(modifier = Modifier.fillMaxWidth().padding(start = 16.dp, end = 16.dp, bottom = 16.dp)) {
            SelectionContainer {
                Text(
                    text = text,
                    modifier = Modifier.padding(16.dp),
                    style = MaterialTheme.typography.bodySmall,
                    fontFamily = FontFamily.Monospace,
                )
            }
        }
    }
}

private fun Context.share(text: String) {
    val send =
        Intent(Intent.ACTION_SEND)
            .setType("text/plain")
            .putExtra(Intent.EXTRA_SUBJECT, "Fenpo problem report")
            .putExtra(Intent.EXTRA_TEXT, text)
    try {
        startActivity(Intent.createChooser(send, null))
    } catch (_: ActivityNotFoundException) {
        // No app takes text; "Copy" is there.
    }
}
