# 验证记录

## 0.1.0（versionCode 1）

- Windows + D 盘 WSL2 Ubuntu 24.04。Linux .NET SDK 10.0.405，NativeAOT 目标 linux-bionic-arm64，NDK 28.0.13004108，API 30。Gradle 9.5.1，JDK 17，compileSdk 36。
- 已从锁定提交重新拉取，校验补丁 SHA-256、应用结果和许可文件。补丁 0001 在同目录原子替换上一代备份，增加损坏旧档不覆盖有效备份的回归用例。
- NitroSharp.Tests 336 项、NitroSharp.NsScript.Tests 6,313 项全部通过，无跳过。启动协议 JVM 测试通过，包括错误引擎、版本类型、权限路径和缺失参数。
- 已编译 FreeType 2.13.3、OpenAL Soft 1.24.3、FFmpeg 8.0.1。最终一次编译复用这三个本地媒体库，重新编译 NativeAOT 与 JNI。具体源包、摘要和解码器列表见 tools/media.sh。
- debug 和未签名 release 均构建成功，debug 签名验证通过。两包均只有 arm64-v8a，五个 ELF 共享库的 LOAD 段对齐不低于 16 KiB，随包许可检查通过。静态核对了 9 个运行库导出和 7 个 JNI 入口。
- 没有运行设备测试，也没有 TYN 主 App 联调。没有真实作品、触控、音视频或存读档实机结论。构建成功不代表游戏兼容。
