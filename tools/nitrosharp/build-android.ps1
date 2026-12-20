param([switch]$ApkOnly, [string]$Ndk = '$HOME/impacto-tools/ndk/28.0.13004108',
      [string]$Dotnet = '$HOME/n2/dotnet', [string]$Cmake = '$HOME/impacto-tools/cmake-3.31.1-linux-x86_64/bin')
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-Location "$PSScriptRoot/../.."
$env:TEMP = $env:TMP = 'D:\DevCache\tmp'
$env:JAVA_TOOL_OPTIONS = '-Djava.io.tmpdir=D:/DevCache/tmp'
$env:GRADLE_USER_HOME = 'D:\DevCache\.gradle'
$env:ANDROID_USER_HOME = 'D:\DevCache\Android'
if (!$ApkOnly) {
    $command = 'export ANDROID_NDK_HOME="{0}" PATH="{1}:{2}:$PATH" N2_BUILD="$HOME/n2" DOTNET_CLI_TELEMETRY_OPTOUT=1; bash tools/nitrosharp/build-native.sh' -f $Ndk,$Dotnet,$Cmake
    wsl.exe --exec bash -lc $command
}
javac -encoding UTF-8 -d build/tests engine/nitrosharp/host-apk/app/src/main/java/com/tyranor/next/n2system/LaunchRequest.java engine/nitrosharp/host-apk/tests/LaunchRequestTest.java
java -cp build/tests com.tyranor.next.n2system.LaunchRequestTest
.\gradlew.bat -p engine/nitrosharp/host-apk testDebugUnitTest assembleDebug assembleRelease --no-daemon
python tools/nitrosharp/check-apk.py
