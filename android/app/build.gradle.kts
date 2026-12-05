plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.android)
    alias(libs.plugins.kotlin.compose)
    alias(libs.plugins.kotlin.serialization)
}

// Release version: -PkopcheVersion=1.2.3 (tools/release.ps1); versionCode = 1*10000 + 2*100 + 3.
val kopcheVersion = (findProperty("kopcheVersion") as String?) ?: "0.1.0"
val kopcheVersionCode = kopcheVersion.split(".").map { it.toInt() }.let { (a, b, c) -> a * 10000 + b * 100 + c }

// Release signing from environment variables only (CI secrets or a local shell); never from files in git.
val keystore: String? = System.getenv("KOPCHE_KEYSTORE")

android {
    namespace = "dev.kopche.deck"
    compileSdk = 36

    defaultConfig {
        applicationId = "dev.kopche.deck"
        minSdk = 26
        targetSdk = 36
        versionCode = kopcheVersionCode
        versionName = kopcheVersion
        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
    }

    signingConfigs {
        if (keystore != null) create("release") {
            storeFile = file(keystore)
            storePassword = System.getenv("KOPCHE_KEYSTORE_PASSWORD")
            keyAlias = System.getenv("KOPCHE_KEY_ALIAS")
            keyPassword = System.getenv("KOPCHE_KEY_PASSWORD")
        }
    }

    buildTypes {
        release {
            if (keystore != null) signingConfig = signingConfigs.getByName("release")
            isMinifyEnabled = false
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    buildFeatures {
        compose = true
        buildConfig = true
    }

    lint {
        // No hardcoded UI strings: everything goes through strings.xml (en + bg).
        error += setOf("HardcodedText", "MissingTranslation")
        abortOnError = true
    }

    testOptions {
        unitTests.isReturnDefaultValues = true
    }
}

kotlin {
    compilerOptions {
        jvmTarget.set(org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_17)
    }
}

dependencies {
    implementation(libs.androidx.core.ktx)
    implementation(libs.androidx.activity.compose)
    implementation(libs.androidx.lifecycle.runtime.compose)
    implementation(libs.androidx.lifecycle.viewmodel.compose)
    implementation(platform(libs.compose.bom))
    implementation(libs.compose.ui)
    implementation(libs.compose.foundation)
    implementation(libs.compose.material3)
    implementation(libs.compose.ui.tooling.preview)
    implementation(libs.kotlinx.coroutines.android)
    implementation(libs.kotlinx.serialization.json)
    implementation(libs.okhttp)
    implementation(libs.zxing.embedded)

    testImplementation(libs.junit)
    testImplementation(libs.kotlinx.coroutines.test)
    testImplementation(libs.json.schema.validator)
    testImplementation(libs.okhttp.mockwebserver)
}
