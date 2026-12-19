# 验证记录

## 0.1.0（versionCode 1）

- Windows + D 盘 WSL2 Ubuntu 24.04。Linux .NET SDK 10.0.405，NativeAOT 目标 linux-bionic-arm64，NDK 28.0.13004108，API 30。Gradle 9.5.1，JDK 17，compileSdk 36。
- 引擎取自仓库内的 `engine/n2system/`。存档备份已并入 SaveSlotStorage，覆盖旧档时只轮换通过校验的上一代文件。
- N2System.Tests 339 项、N2System.NsScript.Tests 6,313 项、LegacyNpsInstall.Tests 39 项全部通过，无跳过。NPA 归档冒烟和 JVM 启动协议测试通过。覆盖损坏存档、只读回退、遮罩转换、错误引擎和协议版本等。
- 旧图像库许可在新程序集名下单独构建验证失败，因此不携带旧许可，不引用原图像库。改用 StbImageSharp 解码、自有 RGBA8 缩放和 PNG 写入。回归包含透明度、裁边、双线性缩放及像素往返。尚未进行实际作品的图像格式和画面对照。
- 已编译 FreeType 2.13.3、OpenAL Soft 1.24.3、FFmpeg 8.0.1。最终一次编译复用这三个本地媒体库，重新编译 NativeAOT 与 JNI。具体源包、摘要和解码器列表见 tools/media.sh。
- debug 和未签名 release 均构建成功，debug 签名验证通过。两包均只有 arm64-v8a，五个 ELF 共享库的 LOAD 段对齐不低于 16 KiB，随包许可检查通过。静态核对了 9 个运行库导出和 7 个 JNI 入口。
- 检查受控文件名、源码、本地 NuGet 包和两份 APK 的解压内容，按 UTF-8、UTF-16LE、UTF-16BE 查找原项目标识。仓库仅三处来源说明命中；APK 仅 assets/licenses/NOTICE 命中。两包合计 10 个原生库和 5 个 DEX 均无命中。静态字符串扫描不覆盖运行时拼接的文本。
- 没有运行设备测试，也没有 TYN 主 App 联调。没有真实作品、触控、音视频或存读档实机结论。构建成功不代表游戏兼容。
