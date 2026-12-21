import java.util.Properties

plugins {
    id("com.android.application")
    // The Flutter Gradle Plugin must be applied after the Android and Kotlin Gradle plugins.
    id("dev.flutter.flutter-gradle-plugin")
}

// The release key is not in the repository. Without it, release builds use the debug key.
val keyFile = rootProject.file("key.properties")
val releaseKey = Properties().apply { if (keyFile.exists()) keyFile.inputStream().use { load(it) } }

android {
    namespace = "io.github.vignesh150606.bluespeaker"
    compileSdk = flutter.compileSdkVersion
    ndkVersion = flutter.ndkVersion

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    defaultConfig {
        // Never change this: Android would treat it as a different app.
        applicationId = "io.github.vignesh150606.bluespeaker"
        minSdk = 26 // Android 8, the first with the audio focus and notification APIs used here
        // From 37 on, reaching the laptop needs the ACCESS_LOCAL_NETWORK permission.
        targetSdk = 36
        // Both come from pubspec.yaml.
        versionCode = flutter.versionCode
        versionName = flutter.versionName
    }

    signingConfigs {
        if (keyFile.exists()) {
            create("release") {
                storeFile = file(releaseKey.getProperty("storeFile"))
                storePassword = releaseKey.getProperty("storePassword")
                keyAlias = releaseKey.getProperty("keyAlias")
                keyPassword = releaseKey.getProperty("keyPassword")
            }
        }
    }

    buildTypes {
        release {
            signingConfig = signingConfigs.getByName(if (keyFile.exists()) "release" else "debug")
        }
    }
}

// The camera library brings code for x86 phones, which the release is not built for. Leaving it
// in would let such a phone install the app, only for it to crash.
androidComponents {
    onVariants(selector().withBuildType("release")) {
        it.packaging.jniLibs.excludes.addAll("lib/x86/**", "lib/x86_64/**")
    }
}

kotlin {
    compilerOptions {
        jvmTarget = org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_17
    }
}

flutter {
    source = "../.."
}

dependencies {
    implementation(project(":engine"))
}
