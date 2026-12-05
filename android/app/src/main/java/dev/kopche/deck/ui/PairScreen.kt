package dev.kopche.deck.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.systemBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import dev.kopche.deck.R
import dev.kopche.deck.net.FoundAgent
import dev.kopche.deck.state.Conn
import dev.kopche.deck.state.ConnectionInfo

/** Shown while the deck is not paired: scan the QR code from the PC's tray menu. */
@Composable
fun PairScreen(
    error: String?,
    connection: ConnectionInfo,
    found: List<FoundAgent>,
    onScan: () -> Unit,
) {
    Column(
        Modifier.fillMaxSize().background(KColors.Background).systemBarsPadding().verticalScroll(rememberScrollState()).padding(24.dp),
        verticalArrangement = Arrangement.Center,
    ) {
        Text(stringResource(R.string.pair_title), color = KColors.Content, fontSize = 24.sp)
        Spacer(Modifier.height(8.dp))
        Text(stringResource(R.string.pair_hint), color = KColors.Muted, fontSize = 15.sp)
        Spacer(Modifier.height(24.dp))

        if (error != null) {
            val text = when (error) {
                "pairing-invalid" -> stringResource(R.string.pair_error_invalid)
                "pairing-expired" -> stringResource(R.string.pair_error_expired)
                "revoked" -> stringResource(R.string.pair_error_revoked)
                "unknown-device", "bad-token" -> stringResource(R.string.pair_error_unknown)
                else -> stringResource(R.string.pair_error_code)
            }
            Text(
                text, color = KColors.Content, fontSize = 14.sp,
                modifier = Modifier.fillMaxWidth().background(KColors.Red.copy(alpha = 0.35f), RoundedCornerShape(12.dp)).padding(12.dp)
                    .semantics { contentDescription = "pair:error:$error" },
            )
            Spacer(Modifier.height(16.dp))
        }

        if (connection.state == Conn.CONNECTING) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                CircularProgressIndicator(Modifier.width(20.dp).height(20.dp), strokeWidth = 2.dp)
                Spacer(Modifier.width(12.dp))
                Text(stringResource(R.string.pair_connecting, connection.host), color = KColors.Content)
            }
            Spacer(Modifier.height(16.dp))
        }

        Button(
            onClick = onScan,
            modifier = Modifier.fillMaxWidth().height(56.dp).semantics { contentDescription = "pair:scan" },
        ) {
            Text("qr_code_scanner", fontFamily = Symbols, fontSize = 22.sp)
            Spacer(Modifier.width(10.dp))
            Text(stringResource(R.string.pair_scan), fontSize = 17.sp)
        }

        Spacer(Modifier.height(28.dp))
        if (found.isEmpty()) {
            Text(stringResource(R.string.pair_searching), color = KColors.Muted, fontSize = 13.sp)
        } else {
            Text(stringResource(R.string.pair_found), color = KColors.Muted, fontSize = 13.sp)
            Spacer(Modifier.height(8.dp))
            found.forEach { a ->
                Row(
                    Modifier.fillMaxWidth().padding(vertical = 4.dp).background(KColors.Surface, RoundedCornerShape(12.dp)).padding(12.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text("computer", fontFamily = Symbols, fontSize = 22.sp, color = KColors.Content)
                    Spacer(Modifier.width(12.dp))
                    Column {
                        Text(a.name, color = KColors.Content, fontSize = 15.sp)
                        Text("${a.host}  ·  ${stringResource(R.string.pair_found_hint)}", color = KColors.Muted, fontSize = 12.sp)
                    }
                }
            }
        }
    }
}
