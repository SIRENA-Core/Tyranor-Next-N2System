# 仓库规则（AGENTS）

这里维护 Tyranor Next 的 N2System Android 外置宿主。先读 README 和 [启动协议](docs/launch-protocol.md)。只能改本仓库，TYN 扫描、启动模块及更新源另行接入。

## 固定契约

- 包名 `com.tyranor.next.n2system`，唯一导出组件 `.N2SystemLaunchActivity`，无 LAUNCHER。运行组件不导出，在 `:game` 进程。
- action `com.tyranor.next.n2system.action.RUN`，标准协议 1、引擎 id `n2system`。不接受外部指定工作目录。不得用隐式 MAIN 兜底。
- NativeAOT 只加载一次；同一线程串行创建、投递事件、tick、取帧、暂停、销毁。RGBA8 像素为借用内存，不跨 tick 使用。
- 游戏脚本和存档是用户数据，不能修改原始资源或批量删除。支持现成汉化与标准/公开档案解密读取，不制作、内置、转换补丁，不写作品特判。
- 保留 LICENSE、NOTICE.md 和随包许可。不得提交游戏文件、密钥、编译缓存、APK 或用户路径配置。

## 源码维护

本仓库是 [CommitteeOfZero/nitrosharp](https://github.com/CommitteeOfZero/nitrosharp) 的独立源码分叉，直接修改 `engine/nitrosharp/`：不维护补丁序列，不在构建时检出引擎，也不在别处保存上游源码副本。固定上游提交记录在 `engine/nitrosharp/source-lock.json`。

- 上游同步：`git cherry-pick -Xsubtree=engine/nitrosharp <上游提交>`，冲突在本仓库按功能解决；同步单独成一个提交，说明新提交、被上游吸收或改写的本地改动，并更新 `source-lock.json` 的固定提交。
- 按功能提交，兼容性修复带回归用例。保留 README 的来源小节、CHANGELOG 首条、LICENSE 和 NOTICE.md 的原版权及第三方声明。除此之外，代码、日志、配置、测试数据及运行产物保留上游 NitroSharp 和第三方库名称；宿主使用 Tyranor / N2System 名称。
- 运行库 ABI 为 `n2system_*`，与 `engine/nitrosharp/host-apk/app/src/main/cpp/host.c` 的 JNI 层同步。命名空间和程序集改动要检查资源名、友元程序集、序列化、夹具及原生符号。
- 宿主自己的代码可以直接修改：`engine/nitrosharp/host-apk/`（Java、资源、Gradle）、`engine/nitrosharp/host-build/`、`tools/nitrosharp/`、`engine/nitrosharp/profiles.json`、`docs/`、README 与 CHANGELOG。

## 游戏识别与存档

- profile 表是唯一白名单：`engine/nitrosharp/profiles.json`，打包为 APK 资产。现有 `ch-noah`（Chaos;Head Noah，NPA + AFS 档案）、`muramasa`（装甲恶鬼村正，NPA 档案、GBK 脚本）、`muramasa-jyanen`（邪念篇，另一套 NPA 字节表）、`kikokugai`（鬼哭街重置版汉化，另一套字节表与条目名密钥）、`demonbane`（斩魔大圣，朝花夕拾汉化版，NPA 字节表也自成一套）和 `kikokugai-2002`（鬼哭街 2002 原版，PK2 档案、NPS 脚本；日文脚本，目录里有 `script.chs` 时加载 GBK 汉化）；其他作品仅待适配，没有 profile，不写作品特判。
- 识别规则：`detect.allOf` 是游戏目录里必须存在的条目，可选的 `detect.noneOf` 排除与相邻作品重合的目录；条目相对游戏目录、按精确大小写、最多一层子目录、不含 `.`／`..`／空段。改后跑 `python tools/nitrosharp/test-profiles.py`，检查格式以及任意两个 profile 不会同时命中同一目录。
- 存档优先 `savedata/N2System/<profile-id>/`（`ch-noah` 即 `savedata/N2System/ch-noah/`），不可写时回退宿主私有目录。改存档逻辑须覆盖损坏文件、只读回退和备份；不引入未发布测试格式的迁移。
- 不读取旧的自定义配置文件；不要再把新的配置格式加回宿主。

## 构建与验证

- **强制**：在设备上推进引擎兼容或测试游戏流程前，必须先按 [启动协议](docs/launch-protocol.md#调试模式仅限开发) 执行 `adb -s <serial> shell setprop debug.tyranor.n2system 1`，启动游戏后确认 logcat `TYN-N2` 输出 `Debug mode: on`，再继续推进；设备重启后重新设置。调试模式玩家默认关闭，不得在应用界面、prefs 或启动 extra 里增加开启入口。
- Windows 使用 PowerShell 7、JDK 17 和 D 盘上的 WSL2 Linux。安装、缓存和临时目录均在 D 盘，环境只在构建进程生效；Gradle 串行。命令见 README。不要用 Windows dotnet 直接跨系统发布。
- 入口：`pwsh -File tools/nitrosharp/build-android.ps1`（仅改 Java 且复用本次原生库时加 `-ApkOnly`），`python tools/nitrosharp/test-profiles.py`。
- 提交前检查 `git diff --cached --check`、启动契约、引擎和脚本单测、profile 快照与互斥、存档路径、NPA/AFS 夹具、两个 APK 的库与许可。改声音、视频或它们的存读档时另跑带 `-p:N2RealMedia=true` 的单测（见移植指南）。原生改动必须重编；仅 Android Java 改动可复用本次构建的原生库。
- 设备验证单独记录系统、架构、版本、输入、存档和冷启动读档证据。没有实测不写兼容。经 TYN 扫描并成功进入后才列为已验证样本，标测试发行版或汉化组、进度，三语标题按中文名 / 英文名 / 日文名。
- push 与 PR 的 CI 仅构建并上传 debug 和未签名 release 工件；正式签名与 GitHub Release 只在 `main` 上手动触发工作流并填写 `release_tag` 时进行。发版必须单独获准，递增 versionCode、修改 versionName 和 CHANGELOG，复核正式签名、标签及 APK 后再发布。测试签名不得用于正式发行。
