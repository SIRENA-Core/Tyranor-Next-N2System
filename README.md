# Tyranor Next · N2System

为 [Tyranor Next](https://github.com/SIRENA-Core/Tyranor-Next)（TYN）提供独立的 Android 外置宿主，用于运行 Nitroplus N2System 视觉小说。

| | |
| --- | --- |
| 当前版本 | 0.1.0（versionCode 1，未发布） |
| 系统要求 | Android 11 及以上、arm64-v8a、Vulkan |
| 启动方式 | [标准 Intent v1](docs/launch-protocol.md)，无桌面入口；TYN 主 App 仍需另行接入 |
| 构建与记录 | [CI](../../actions/workflows/build.yml) · [验证范围](docs/validation.md) · [变更记录](CHANGELOG.md) |

## 使用和兼容范围

保留完整游戏目录结构，放在宿主能读取的共享存储中。首次启动按系统提示允许访问文件。不要把游戏放在其他应用的 Android/data 或 Android/obb 目录。

- 运行库包含 NPA、散装 NSS 和早期 PAK v3 配合 game.ini / sys.ini 的读取路径。仅凭文件扩展名不能保证兼容。
- 现成汉化按其说明放入游戏目录，不额外转换。保留已有横排脚本数据读取路径，不执行 Windows DLL，不处理加密或加壳汉化。随包提供中日文字体。
- 横屏全屏，按游戏原始比例居中。点按对应鼠标左键，返回键对应 Esc。手柄方向键移动，A 确认、B 返回、L1 快存、R1 快读，实际响应取决于脚本和菜单状态。
- 存档优先写到游戏根目录的 `savedata/<引擎目录>/<profile-id>/`，不可写时回退到宿主私有目录。覆盖前校验旧档，通过后在同目录保留一代 `.bak`。需恢复时先退出游戏、另存当前文件，再复制备份去掉后缀。卸载前请备份私有存档。更换脚本或版本后不保证互读。

## 已验证样本

暂无。本宿主只完成构建和非设备检查。后续样本按「中文名 / 英文名 / 日文名」列出作品名，注明所测发行版或汉化组和实际推进范围。

## 待办（按游玩影响）

| 优先级 | 范围 | 当前状态及下一步 |
| --- | --- | --- |
| P0 | 启动与存读档 | 主 App 注册、扫描和拉起；验证实际游戏进对话、跨进程读档、只读回退、异常退出及换脚本后的行为 |
| P1 | 自动推进、回看语音 | 已有按字数等待和语音回放调用路径；核对语音结束时机、打断、自动模式切换与历史页触控 |
| P1 | 触控、控制器、音视频 | 验证后台恢复和输出设备切换，补摇杆、按键配置及未覆盖的媒体格式 |
| P2 | 画面特效 | Lens 有实现；Box blur 已覆盖部分图像、遮罩和 Plain 效果，需对照实际画面；Motion blur 待补 |

## 仓库结构与构建

- `android/`：Java 入口、SurfaceView、JNI、Gradle 工程和契约测试。
- `engine/n2system/`：[固定提交和补丁摘要](engine/n2system/source-lock.json)、补丁、字体。
- `tools/`：拉取和校验源码、构建 NativeAOT 与媒体库、检查 APK。维护规则见 [AGENTS.md](AGENTS.md)。

需要 JDK 17、Android SDK 36 / Build Tools 36.0.0，Linux x86_64 侧需要 .NET SDK 10.0.405、NDK 28.0.13004108、CMake 3.31、Ninja、make、Git、curl、Python 3 和 C/C++ 编译工具。首次构建需联网。

Windows 使用 PowerShell 7，原生库在 WSL2 构建，Gradle 在 Windows 构建。脚本默认使用 D 盘缓存；Linux 工具路径可通过 `-Ndk`、`-Dotnet`、`-Cmake` 指定，后两项是可执行文件所在目录。

```powershell
pwsh -File tools/build-android.ps1
# 仅改 Java 且已有本次构建的原生库和许可时
pwsh -File tools/build-android.ps1 -ApkOnly
```

Linux / CI 设置 ANDROID_HOME、ANDROID_NDK_HOME 和 PATH 后：

```bash
bash tools/build-native.sh
bash gradlew -p android assembleDebug assembleRelease
python3 tools/check-apk.py
```

产物在 `android/app/build/outputs/apk/`：`debug/app-debug.apk` 可供测试，`release/app-release-unsigned.apk` 未签名。仓库不含游戏、汉化或正式签名。许可见 [LICENSE](LICENSE) 和 [NOTICE](NOTICE)，随包许可位于 assets/licenses。
