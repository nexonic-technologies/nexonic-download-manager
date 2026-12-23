plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
    id("org.jetbrains.kotlin.plugin.compose")
}

// Release builds make one APK per processor type (see splits below); run them on their own, not together with debug.
val releaseBuild = gradle.startParameter.taskNames.any { it.contains("Release", ignoreCase = true) }

android {
    // Nexonic's profile listers for the video engine (engine/nexonic_profiles.py), shared with the desktop apps.
    sourceSets["main"].assets.srcDir("../../engine")
    namespace = "com.nexonic.downloadmanager"
    compileSdk = 35

    defaultConfig {
        applicationId = "com.nexonic.downloadmanager"
        minSdk = 29
        targetSdk = 35
        // Same version as the Mac and Windows apps (VERSION at the repository root), e.g. 0.6.7 -> code 607.
        val version = rootProject.file("../VERSION").readText().trim()
        val (major, minor, patch) = version.split(".").map { it.takeWhile(Char::isDigit).ifEmpty { "0" }.toInt() }
        versionCode = major * 10000 + minor * 100 + patch
        versionName = version
        // The video engine (Python, yt-dlp, ffmpeg) is native code. Debug builds: phones (ARM) plus x86_64 for emulators.
        // Release builds pick their processor types with the splits below (Gradle refuses both at once).
        if (!releaseBuild) ndk { abiFilters += listOf("arm64-v8a", "armeabi-v7a", "x86_64") }
        // Only the app's own languages: the libraries' texts in about 80 other languages are left out of the APK.
        resourceConfigurations += listOf("en", "ar", "de", "es", "fr", "hi", "in", "ja", "ko", "pt", "ru", "tr", "ur", "vi", "zh-rCN", "zh-rTW")
    }

    // The engine is about 50 MB per processor type, so the release is one APK per type: arm64 (almost every phone)
    // and 32-bit ARM (older phones). Debug builds stay a single APK for every type (emulators, screenshots).
    splits {
        abi {
            isEnable = releaseBuild
            reset()
            include("arm64-v8a", "armeabi-v7a")
            isUniversalApk = false
        }
    }

    // Release signing comes from the environment (GitHub secrets); keys are never stored in the repository.
    val keystore = System.getenv("NDM_ANDROID_KEYSTORE")
    signingConfigs {
        if (!keystore.isNullOrEmpty() && file(keystore).exists()) {
            create("release") {
                storeFile = file(keystore)
                storeType = "pkcs12"
                storePassword = System.getenv("NDM_ANDROID_KEYSTORE_PASSWORD")
                keyAlias = System.getenv("NDM_ANDROID_KEY_ALIAS")
                keyPassword = System.getenv("NDM_ANDROID_KEY_PASSWORD")
            }
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
            signingConfig = signingConfigs.findByName("release")
        }
        debug {
            applicationIdSuffix = ".debug"
            versionNameSuffix = "-debug"
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions { jvmTarget = "17" }
    buildFeatures {
        compose = true
        buildConfig = true
    }
    packaging {
        resources {
            excludes += "/META-INF/{AL2.0,LGPL2.1}"
            // Number tables of post-quantum ciphers that come along with the PDF library's Bouncy Castle: 8 MB no code here
            // reads (that code itself is already left out by R8; see "Check the APKs" in .github/workflows/android.yml).
            excludes += "/org/bouncycastle/pqc/**"
        }
        // The app's code is packed like everything else in the APK (about 4 MB less to download); Android unpacks and
        // compiles it when the app is installed.
        dex { useLegacyPackaging = true }
        // The video engine runs its programs from the installed native libraries, so they must be unpacked.
        jniLibs { useLegacyPackaging = true }
    }
    testOptions {
        unitTests.isReturnDefaultValues = true
        // A failing test prints its whole message (the random-input test names the seed and the input there).
        unitTests.all {
            it.testLogging {
                events("failed")
                exceptionFormat = org.gradle.api.tasks.testing.logging.TestExceptionFormat.FULL
                showStandardStreams = false
            }
        }
    }
    lint {
        abortOnError = false
        checkReleaseBuilds = false
    }
}

// The video engine's Python without the parts no program on a phone can use (about 2 MB less).
tasks.matching { it.name.matches(Regex("merge(Debug|Release)NativeLibs")) }.configureEach {
    val script = rootProject.file("../scripts/slim-android-python.py")
    inputs.file(script)
    doLast {
        val bundles = outputs.files.asFileTree.matching { include("**/libpython.zip.so") }.files.map { it.path }
        check(bundles.isNotEmpty()) { "libpython.zip.so was not found: the video engine would be missing" }
        val done = ProcessBuilder(listOf("python3", script.path) + bundles).inheritIO().start().waitFor()
        check(done == 0) { "slim-android-python.py failed" }
    }
}

dependencies {
    val composeBom = platform("androidx.compose:compose-bom:2024.12.01")
    implementation(composeBom)
    implementation("androidx.core:core-ktx:1.15.0")
    // Profile Batch reads a profile like a visitor in a WebView profile of its own, apart from the browser's sign-in.
    implementation("androidx.webkit:webkit:1.12.1")
    implementation("androidx.activity:activity-compose:1.9.3")
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.material3:material3")
    implementation("androidx.compose.material:material-icons-extended")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.9.0")
    // QR scanner for links shown by the desktop apps (Apache-2.0, ZXing).
    implementation("com.journeyapps:zxing-android-embedded:4.3.0")
    // Video engine: yt-dlp (with Python) and ffmpeg, the same engine as the Mac and Windows apps.
    val youtubedlAndroid = "0.18.1"
    implementation("io.github.junkfood02.youtubedl-android:library:$youtubedlAndroid")
    // FFmpeg is not taken from youtubedl-android (a 78 MB general-purpose build): scripts/build-ffmpeg.sh builds a
    // re-packing-only one into src/main/jniLibs as libffmpeg.so and libffprobe.so, where the library looks for it.
    // Converter: videos and sound through the phone's own encoders (AndroidX Media3, Apache-2.0), and PDFs (PdfBox for
    // Android, Apache-2.0).
    val media3 = "1.5.1"
    implementation("androidx.media3:media3-transformer:$media3")
    implementation("androidx.media3:media3-effect:$media3")
    implementation("androidx.media3:media3-common:$media3")
    implementation("com.tom-roush:pdfbox-android:2.0.27.0")
    debugImplementation("androidx.compose.ui:ui-tooling")

    testImplementation("junit:junit:4.13.2")
    // The real org.json for unit tests (the Android one is only a stub there).
    testImplementation("org.json:json:20240303")
}
