plugins { id("com.android.application") }

val libs = rootDir.resolve("../build/libs")
val notices = tasks.register<Sync>("stageNotices") {
    from(rootDir.resolve("../LICENSE"), rootDir.resolve("../NOTICE"), rootDir.resolve("../build/licenses"))
    into(layout.buildDirectory.dir("generated/notices/licenses"))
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
            check(libs.resolve("arm64-v8a/libaether_n2system$suffix.so").isFile) { "Run tools/build-native.sh first" }
        }
        check(libs.resolve("arm64-v8a/libtyn_n2.so").isFile)
    }
}
