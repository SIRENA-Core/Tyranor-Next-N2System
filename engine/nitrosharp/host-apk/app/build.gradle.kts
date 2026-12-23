plugins { id("com.android.application") }

dependencies {
    implementation("com.google.code.gson:gson:2.11.0")
    testImplementation("junit:junit:4.13.2")
}

val libs = rootDir.resolve("../../../build/jni")

// Release signing comes only from the environment. Without it the release APK stays unsigned.
val signingEnv = listOf("ANDROID_KEYSTORE_FILE", "ANDROID_KEYSTORE_PASSWORD", "ANDROID_KEY_ALIAS", "ANDROID_KEY_PASSWORD")
    .associateWith { providers.environmentVariable(it).orNull.orEmpty() }
val signRelease = signingEnv.values.any { it.isNotEmpty() }
if (signRelease) {
    val missing = signingEnv.filterValues { it.isEmpty() }.keys
    require(missing.isEmpty()) { "Incomplete release signing configuration, missing: $missing" }
}
val notices = tasks.register<Sync>("stageNotices") {
    from(listOf(rootDir.resolve("../../../LICENSE"), rootDir.resolve("../../../NOTICE.md"), rootDir.resolve("../../../build/licenses"))) { into("licenses"); exclude("OFL.txt") }
    from(rootDir.resolve("../profiles.json")) { into("tyn") }
    into(layout.buildDirectory.dir("generated/notices"))
}
android {
    namespace = "com.tyranor.next.n2system"
    compileSdk = 36
    buildToolsVersion = "36.0.0"
    ndkVersion = "28.0.13004108"
    defaultConfig {
        applicationId = "com.tyranor.next.n2system"
        minSdk = 30
        targetSdk = 36
        versionCode = 1
        versionName = "0.1.0"
        ndk { abiFilters += "arm64-v8a" }
    }
    if (signRelease) {
        val release = signingConfigs.create("release") {
            storeFile = file(signingEnv.getValue("ANDROID_KEYSTORE_FILE"))
            storePassword = signingEnv.getValue("ANDROID_KEYSTORE_PASSWORD")
            keyAlias = signingEnv.getValue("ANDROID_KEY_ALIAS")
            keyPassword = signingEnv.getValue("ANDROID_KEY_PASSWORD")
        }
        buildTypes.getByName("release").signingConfig = release
    }
    sourceSets.getByName("main") {
        jniLibs.srcDir(libs)
        assets.srcDir(layout.buildDirectory.dir("generated/notices").get().asFile)
    }
    packaging.jniLibs.useLegacyPackaging = true
}
tasks.named("preBuild") {
    dependsOn(notices)
    doFirst {
        for (suffix in listOf("", "_media", "_openal", "_freetype")) {
            check(libs.resolve("arm64-v8a/libn2system$suffix.so").isFile) { "Run tools/nitrosharp/build-native.sh first" }
        }
        check(libs.resolve("arm64-v8a/libtyn_n2.so").isFile)
    }
}
