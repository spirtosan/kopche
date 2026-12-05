package dev.kopche.deck.ui

import android.annotation.SuppressLint
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.PowerManager
import android.provider.Settings
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import androidx.lifecycle.compose.LifecycleResumeEffect
import dev.kopche.deck.R
import dev.kopche.deck.log.KLog

/** Phone families that need different steps to keep the deck running (docs/ux.md §8). */
enum class VendorProfile { XIAOMI, HUAWEI, MEDIATEK_BUDGET, STANDARD;
    companion object {
        fun detect(context: Context): VendorProfile {
            val m = Build.MANUFACTURER.lowercase()
            return when {
                m in setOf("xiaomi", "redmi", "poco") -> XIAOMI
                m in setOf("huawei", "honor") -> HUAWEI
                installed(context, "com.mediatek.duraspeed") -> MEDIATEK_BUDGET
                else -> STANDARD
            }
        }

        private fun installed(context: Context, pkg: String) =
            runCatching { context.packageManager.getPackageInfo(pkg, 0); true }.getOrDefault(false)
    }
}

/** One thing to switch on. [done] null = Android cannot tell us (OEM switches): the user checks it. */
private class Step(val id: String, val title: Int, val detail: Int, val done: Boolean?, val open: (Context) -> Boolean)

/** Tries each screen in order (OEM screens move between versions); false when none opens. */
private fun tryOpen(context: Context, vararg intents: Intent): Boolean {
    for (i in intents) {
        val ok = runCatching { context.startActivity(i.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)); true }.getOrDefault(false)
        if (ok) { KLog.i("RELIABLE", "event" to "opened", "screen" to (i.component?.className ?: i.action)); return true }
    }
    KLog.i("RELIABLE", "event" to "no-screen")
    return false
}

private fun component(pkg: String, cls: String) = Intent().setComponent(ComponentName(pkg, cls))
private fun appDetails(context: Context) = Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:${context.packageName}"))

@SuppressLint("BatteryLife") // a dedicated deck is exactly the case this exemption is for
private fun batteryStep(context: Context): Step {
    val pm = context.getSystemService(PowerManager::class.java)
    return Step("battery", R.string.rel_battery, R.string.rel_battery_detail, pm.isIgnoringBatteryOptimizations(context.packageName)) {
        tryOpen(
            it,
            Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS, Uri.parse("package:${it.packageName}")),
            Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS),
            appDetails(it),
        )
    }
}

private fun overlayStep(context: Context) =
    Step("overlay", R.string.rel_overlay, R.string.rel_overlay_detail, Settings.canDrawOverlays(context)) {
        tryOpen(it, Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION, Uri.parse("package:${it.packageName}")), appDetails(it))
    }

private fun stepsFor(vendor: VendorProfile, context: Context): List<Step> {
    val pinning = Step("pin", R.string.rel_pin, R.string.rel_pin_detail, null) {
        tryOpen(it, Intent("android.settings.SCREEN_PINNING_SETTINGS"), Intent(Settings.ACTION_SECURITY_SETTINGS))
    }
    return when (vendor) {
        VendorProfile.XIAOMI -> listOf(
            Step("autostart", R.string.rel_autostart, R.string.rel_xiaomi_autostart_detail, null) {
                tryOpen(it, component("com.miui.securitycenter", "com.miui.permcenter.autostart.AutoStartManagementActivity"), appDetails(it))
            },
            Step("battery-oem", R.string.rel_battery, R.string.rel_xiaomi_battery_detail, null) {
                tryOpen(
                    it,
                    component("com.miui.powerkeeper", "com.miui.powerkeeper.ui.HiddenAppsConfigActivity")
                        .putExtra("package_name", it.packageName).putExtra("package_label", it.getString(R.string.app_name)),
                    appDetails(it),
                )
            },
            overlayStep(context), pinning,
        )
        VendorProfile.HUAWEI -> listOf(
            Step("app-launch", R.string.rel_autostart, R.string.rel_huawei_launch_detail, null) {
                tryOpen(
                    it,
                    component("com.huawei.systemmanager", "com.huawei.systemmanager.startupmgr.ui.StartupNormalAppListActivity"),
                    component("com.huawei.systemmanager", "com.huawei.systemmanager.optimize.process.ProtectActivity"),
                    appDetails(it),
                )
            },
            batteryStep(context), overlayStep(context), pinning,
        )
        VendorProfile.MEDIATEK_BUDGET -> listOf(
            Step("duraspeed", R.string.rel_duraspeed, R.string.rel_duraspeed_detail, null) {
                val launch = it.packageManager.getLaunchIntentForPackage("com.mediatek.duraspeed")
                if (launch != null) tryOpen(it, launch, appDetails(it)) else tryOpen(it, appDetails(it))
            },
            batteryStep(context), overlayStep(context), pinning,
        )
        VendorProfile.STANDARD -> listOf(batteryStep(context), overlayStep(context), pinning)
    }
}

/** "Make this deck reliable": the steps for this phone, each with a button to the right settings screen. */
@Composable
fun ReliabilityDialog(onClose: () -> Unit) {
    val context = LocalContext.current
    val vendor = remember { VendorProfile.detect(context) }
    var refresh by remember { mutableIntStateOf(0) }
    LifecycleResumeEffect(Unit) { refresh++; onPauseOrDispose { } } // statuses change in other apps
    val steps = remember(refresh) { stepsFor(vendor, context) }
    Dialog(onDismissRequest = onClose, properties = DialogProperties(usePlatformDefaultWidth = false)) {
        Column(
            Modifier.fillMaxSize().padding(16.dp).background(KColors.Surface, RoundedCornerShape(20.dp)).padding(20.dp)
                .verticalScroll(rememberScrollState()).semantics { contentDescription = "reliable:${vendor.name.lowercase()}" },
        ) {
            Text(stringResource(R.string.rel_title), color = KColors.Content, fontSize = 20.sp)
            val phone = remember { runCatching { Settings.Global.getString(context.contentResolver, Settings.Global.DEVICE_NAME) }.getOrNull() ?: "${Build.MANUFACTURER} ${Build.MODEL}" }
            Text(stringResource(R.string.rel_intro, phone), color = KColors.Muted, fontSize = 13.sp)
            Spacer(Modifier.height(12.dp))
            steps.forEachIndexed { i, s ->
                Row(Modifier.fillMaxWidth().padding(vertical = 6.dp).semantics { contentDescription = "rel-step:${s.id}:${s.done}" }, verticalAlignment = Alignment.CenterVertically) {
                    Text(
                        when (s.done) { true -> "check_circle"; false -> "radio_button_unchecked"; null -> "help" },
                        fontFamily = Symbols, fontSize = 24.sp,
                        color = when (s.done) { true -> KColors.Green; false -> KColors.Muted; null -> KColors.Amber },
                    )
                    Spacer(Modifier.width(12.dp))
                    Column(Modifier.weight(1f)) {
                        Text("${i + 1}. ${stringResource(s.title)}", color = KColors.Content, fontSize = 15.sp)
                        Text(stringResource(s.detail), color = KColors.Muted, fontSize = 12.sp)
                    }
                    if (s.done != true) TextButton(onClick = { s.open(context) }) { Text(stringResource(R.string.rel_open)) }
                }
            }
            Spacer(Modifier.height(8.dp))
            Text(stringResource(R.string.rel_footer), color = KColors.Muted, fontSize = 12.sp)
            TextButton(onClick = onClose, modifier = Modifier.align(Alignment.End)) { Text(stringResource(R.string.settings_close)) }
        }
    }
}
