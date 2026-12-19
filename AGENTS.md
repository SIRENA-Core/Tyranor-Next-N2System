# 仓库规则（AGENTS）

这里维护 Tyranor Next 的 N2System Android 外置宿主。先读 README 和 [启动协议](docs/launch-protocol.md)。只能改本仓库，TYN 扫描、启动模块及更新源另行接入。

## 固定契约

- 包名 `com.tyranor.next.n2system`，唯一导出组件 `.N2SystemLaunchActivity`，无 LAUNCHER。运行组件不导出，在 `:game` 进程。
- action `com.tyranor.next.n2system.action.RUN`，标准协议 1、引擎 id `n2system`。不接受外部指定工作目录。不得用隐式 MAIN 兜底。
- NativeAOT 只加载一次；同一线程串行创建、投递事件、tick、取帧、暂停、销毁。RGBA8 像素为借用内存，不跨 tick 使用。
- 游戏脚本和存档是用户数据，不能修改原始资源或批量删除。支持现成汉化，不制作、内置、转换补丁，不写作品特判；加密、加壳汉化跳过。
- 保留 LICENSE、NOTICE 和随包许可。不得提交游戏文件、密钥、编译缓存、APK 或用户路径配置。

## 源码维护

本仓库是独立源码分叉，直接修改 `engine/n2system/`，不维护链接到外部仓库的补丁序列，不在构建时检出引擎。按功能提交，兼容性修复带回归用例。保留 README 的来源小节、CHANGELOG 首条、LICENSE 和 NOTICE 的原版权及第三方声明。除此之外，代码、日志、配置、测试数据及运行产物使用 Tyranor / N2System 名称。

- 运行库 ABI 为 `n2system_*`，声明在 `runtime/include/n2system.h`，与 `android/app/src/main/cpp/host.c` 同步。命名空间和程序集改动要检查资源名、友元程序集、序列化、夹具及原生符号。
- 游戏配置为 `n2system.json` 或 `profiles.json`，存档优先 `savedata/N2System/<profile-id>/`。改存档逻辑须覆盖损坏文件、只读回退和备份。不要引入未发布测试格式的迁移。
- 静态图像用 StbImageSharp 和 RgbaCodec，不要引入与程序集名绑定的旧许可。第三方包更换后复核许可证和 APK 内声明。

## 构建与验证

- Windows 使用 PowerShell 7、JDK 17 和 D 盘上的 WSL2 Linux。安装、缓存和临时目录均在 D 盘，环境只在构建进程生效；Gradle 串行。命令见 README。不要用 Windows dotnet 直接跨系统发布。
- 提交前检查 `git diff --cached --check`、启动契约、引擎和脚本单测、早期安装与存档路径测试、NPA 冒烟、两个 APK 的库与许可。原生改动必须重编；仅 Android Java 改动可复用本次构建的原生库。
- 设备验证单独记录系统、架构、版本、输入、存档和冷启动读档证据。没有实测不写兼容。经 TYN 扫描并成功进入后才列为已验证样本，标测试发行版或汉化组、进度，三语标题按中文名 / 英文名 / 日文名。
- CI 仅构建并上传 debug 和未签名 release 工件。发版必须单独获准，递增 versionCode、修改 versionName 和 CHANGELOG，复核正式签名、标签及 APK 后再发布。测试签名不得用于正式发行。
