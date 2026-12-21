// The audio engine in plain Kotlin, with nothing from Android, so it can run and be
// tested on a PC against the real laptop program.
plugins {
    id("org.jetbrains.kotlin.jvm")
}

java {
    sourceCompatibility = JavaVersion.VERSION_17
    targetCompatibility = JavaVersion.VERSION_17
}

kotlin {
    compilerOptions {
        jvmTarget = org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_17
    }
}

dependencies {
    testImplementation(kotlin("test"))
}

tasks.test {
    useJUnitPlatform()
    systemProperty("vectors", rootDir.resolve("../../shared/protocol-vectors.json").path)
}

// Plays from a real laptop program into a WAV file: see Harness.kt.
tasks.register<JavaExec>("harness") {
    classpath = sourceSets.test.get().runtimeClasspath
    mainClass = "io.github.vignesh150606.bluespeaker.engine.HarnessKt"
}
