# 验证记录

## 0.1.0（未发布）· NitroSharp rebuild e3869842

### 构建和测试

- 在 D 盘 WSL2 Ubuntu 24.04 用 .NET SDK 10.0.405、NDK 28.0.13004108 编译 linux-bionic-arm64 NativeAOT 与 JNI。复用本机此前由 media.sh 生成的 FreeType、OpenAL Soft 和 FFmpeg 共享库；不是从空缓存全量重建。
- Windows Gradle 串行生成 debug 和未签名 release。LaunchRequest 测试通过。两包的 arm64-v8a、5 个共享库、16 KiB LOAD 对齐、许可和 tyn/profiles.json 资产检查通过。
- `python tools/nitrosharp/test-profiles.py`：11 项通过，含来源、快照、必需/排除文件和两条规则合并后同时命中的反例。
- Linux 单测当前基线：`test-upstream.py` 返回 0，NitroSharp.Tests 175/176，NitroSharp.NsScript.Tests 5903/5904；带 `-p:N2RealMedia=true`（x86-64 FFmpeg 4.4.6 与 OpenAL Soft，`ALSOFT_DRIVERS=null`）的 NitroSharp.Tests 187/188，唯一失败是下面的 `EntityQueryTests`。两个失败从上游 e3869842 原样导入时就有（当时 NitroSharp.Tests 68/69，NitroSharp.NsScript.Tests 5589/5590）：
  - `EntityQueryTests.InvalidQueriesDoNotParse(query: "foo/")`
  - `LexerTests.ValidIdentifier(text: "bg165_03_3_O-FRONT見上げ_a")`
- 在 Linux SDK 环境执行 `python3 tools/nitrosharp/test-upstream.py`。CI 按完整用例名比对这两个已知失败，不跳过执行；若上游修复，删除对应例外。

### 装甲恶鬼村正 · MuMu 1（Android 15，非真机）

中文版（GBK，汉化组未记录），经协议 v1 显式 Intent 启动 debug APK，未经 TYN 扫描。arm64 媒体库按 FFmpeg 4.4.6 重新构建；`testDebugUnitTest`、debug 与未签名 release、`check-apk.py` 通过。手机布局 1920×1080 / 280 dpi，平板布局 2560×1600（用 `wm size`／`wm density` 临时切换，测后复原）。

| 项目 | 手机 | 平板 |
| --- | --- | --- |
| 标题画面与触控 | 通过 | 通过 |
| 官方设定 | 通过，滑块可拖 | 显示正常，未拖 |
| 鉴赏 | 能打开和返回，栏目面板空白 | 未测 |
| 正文、翻页、等待图标 | 通过 | 通过 |
| 返回键分流 | 正文开菜单；菜单、设定、回看里只关当前层 | 通过 |
| 回看 | 能显示，手指滑动可翻 | 能显示；内容不足一屏，只看到滑块动 |
| 官方界面存读档 | 通过，含冷启动从标题读档 | 通过 |
| 片头影片 `mvOP.ngs` | 能播放，点击可跳过（临时启动脚本单独触发） | 未测 |

- 影片需要游戏目录里有 `dx/`。
- 实测中修复：关菜单后剧情卡死、读档确认框点不动、点击穿透到存档槽、读档后正文出框、存完槽位仍显示空白、开过设定后静音、部分 `cg2/` 与结尾曲找不到、回看不能滑动。
- 未验证：BGM、音效、语音的实际听感（只确认有音频流、存档记下了 BGM 和语音）、选项画面、手柄、长时间游玩与通关、真机。
- 已知遗留：鉴赏栏目面板空白（疑似缺图标，未排查）；脚本指定的“黑体”回退到 Noto；剧情里有两条 `Unresolved identifier 'SL_Rightdown…'` 报错；视频不随读档恢复；`SetTone` 与模糊滤镜不进存档；更早开发版的槽位存档读不了。

### 装甲恶鬼村正 邪念篇 · MuMu 0（Android 15，ARM 指令转译，非真机）

中文版（心游汉化，已合并进 `nss.npa`），经协议 v1 启动 debug APK，未经 TYN 扫描。分辨率 1280×720。

- 设备上走通：声明与标题、官方设定、官方菜单与跳过、路线选择、角色选择。`mad101_04a` 剧情自然触发的影片 `dx/mv正宗ＶＳ村正.ngs` 截到了画面。第二条路线 14 章跳过到结局，点击片尾卡后回到标题；第三条路线在 `mad309_01` 选「将火乃作为元凶处置」，经 `mad324_01` 到结局，演职员表随片尾曲滚动约 4 分钟后回到标题。最终包上这一轮连续运行约 16 分钟，没有冻屏、解码失败或异常。
- x86-64 无头（lavapipe，WSL2，空音频设备）：三条路线都扫通。路线 1 经全部角色选择和 `mad102_03c` 的问答到 `mad110_02ed`，片尾开始滚动后停止观察；路线 2 到 `mad206_04`，路线 3 到 `mad324_01`，两条都放完片尾回到标题（路线 3 的无头结果早于 BGM 与片尾修复，修复后由设备复跑）。没有卡死、解码失败或未处理异常。`mad199` 返歌篇和 `mad310`～`mad313` 分支没有走。
- 随机冻屏已定位并规避。NativeAOT 用 `SIGRTMIN` 打断线程做 GC，在 `libhoudini` 下会破坏被打断线程的现场。同一个 arm64 压测程序在 MuMu 0 上对照（带校验的纯整数计算 + 频繁 GC，每轮 4～7 秒）：发信号 21 轮里 5 轮访问越界崩溃，另有一轮较长的测试算错过一次；不发信号 21 轮全部正常，GC 停顿没有变长。处理办法见移植指南的 `suspend.c`。此前偶发的 `bad huffman code`、JPEG 解码空引用在修复后的设备运行中没有再出现，同样的图在 x86-64 上也都能解码。
- 存读档：在 `mad101_04a` 正文用官方界面存到第一格，冷启动后从标题读回，立绘、背景和正文页一致，能继续翻页。平板布局 1920×1200：标题、读取界面和触控映射正常；游戏中途切换尺寸再切回，不重启、不丢进度。鉴赏菜单四栏图标齐全；选项文字从条身开始，不压尖角。
- 镜头与特效：无头核对了 `mad104_03b`、`mad108_01`、`mad199_08` 的镜头推移，以及雨、花瓣、波形、涟漪、碎裂、透镜和模板。标题的雪在设备上确认；其余特效没有在设备上逐个看。
- 单测：`test-upstream.py` 返回 0，NitroSharp.Tests 198/199、NitroSharp.NsScript.Tests 5910/5911；带 `-p:N2RealMedia=true` 为 212/213；失败项只有上面两个已知用例。`test-profiles.py` 11 项通过。
- 未验证：声音实际听感、真机（真机不受冻屏修复影响，仍照常发信号）。
- 原引擎没有公开的部分按脚本用法推定：波形、碎裂、透镜的具体曲线，雨和花瓣的密度观感，可能与 PC 版有细微差别。

以下各节是村正适配之前的记录，其中 `resume.bin` 进度重放和空音频设备已被上面的实现取代。

### 村正长流程实跑（MuMu 1，debug 包）

从新游戏开快进推进，经官方悬浮条按键与点按操作。自然到达：第一章末 OP `mvOP.ngs` 完整播放；第二至四章 10 个以上真实选项（二选一与三选一）点按生效；第五章末坏结局 `mz01_003`（GAME OVER）后回到标题。中途多次重启进程并用快速存档继续，不是一次连续通过。平板布局（2560×1600）复核了选项显示与点按，测后复原。

未解决：

- 长时间运行后偶发冻结或 `SIGABRT`。取到的两次冻结现场都停在 .NET GC 标记阶段，内存持续上涨；同一存档在 WSL x64 无界面环境下未复现。根因未确认，未在 arm64 真机验证。
- 一次通关回到标题后残留左侧立绘（快照中仍带 `StL02`／`StL03`）；不读档直接走结局时未复现。
- 少数图片偶发解码失败（原因未确认），现在只缺该图，不再退出。
- `CreateStencil`、`DrawEffect` 等内置函数未实现；`MoveCamera` 不移动画面。

### 启动设置（本地测试，无设备）

- Android 构建入口执行 `testDebugUnitTest`。6 项 JVM 测试覆盖协议键、缺失/非法输入、长度、字段类型、四档帧率和默认 → 自定义 → 默认的行为。以 2340×1080 容器、1280×720 游戏为例，拉伸使视图从 1920×1080 变为 2340×1080；绘制耗时 5 ms 时，从 60 改为 30 的调度延时从 11 变为 28 ms；互换手柄后 A/B 键码由 40/41 变为 41/40。
- 运行 `python3 tools/nitrosharp/make-fixture.py`，再执行 `dotnet run --project tools/nitrosharp/host-tests -c Release -- build/nitro-smoke ch-noah`。使用宿主的真实选择函数、模拟设备工厂，验证 Vulkan 与 GLES 两种优先顺序、首选失败回退和两者失败报错；对生成目录执行实际 profile 选择和启动脚本存在性检查。
- 以上验证的是生产代码的计算、映射和选择逻辑，不是 Android 帧率实测或 GPU 初始化。以下 MuMu 记录早于设置接入，不代表新设置已完成设备联调。

### Android 15 · MuMu 0（非真机）

运行 `python tools/nitrosharp/make-fixture.py` 生成独立的合成目录，使用标准 v1 显式 Intent 启动 debug APK。夹具含空 NPA/AFS、解出的 NSS 和本地 PNG；未覆盖非空封包解码、真实作品或 TYN 扫描。

| 场景 | 实测 |
| --- | --- |
| 正常包 | MuMu 走 KHR；手机 2340×1080 / 420 dpi，平板 1920×1200 / 240 dpi。RGB 色条顺序和顶部白条正确，点击后背景蓝转红。 |
| 只缺核心入口 | 构建时向 WSL 的 build-native.sh 传 `N2_TEST_MISSING_VK=core`，保留 KHR，仍由 Vulkan 出图。 |
| 核心和 KHR 都缺 | `N2_TEST_MISSING_VK=1` 令两个查找都失败；EGL pbuffer + OpenGL ES 3 出图，读档及 RGB 采样正常。测试后用未注入故障的正常构建覆盖。 |
| 进度恢复 | 游戏根目录 `savedata/N2System/ch-noah/resume.bin` 实际写入，强停冷启后恢复红底；第二次推进后破坏主文件，冷启从 .bak 恢复第一次进度。 |
| 写入失败 | 用同名普通文件阻止创建 savedata 目录，验证保存和冷启恢复均走私有目录。 |
| 重建 | 首轮切换布局后出现 .NET Finalizer SIGSEGV。补齐资源释放并防止子对象在 VkDevice 销毁后再次调度；复测切换与还原尺寸、密度未复现。 |

### 屏幕按键与调试信息（本地测试与 MuMu）

- `testDebugUnitTest` 新增 `TouchModelTest`：检查每页按键标签唯一、每个键码都出现在引擎默认输入表真正绑定的集合里（Return／Space／KeypadEnter／Escape／Backspace／四向箭头／F5），第一页覆盖触屏够不到的确认、返回与存档，释放列表覆盖所有页，翻页在两个页面间循环不越界，`clamp` 把越界值拉回并把 NaN 换成默认值。
- MuMu 1（Android 15，1920×1080），debug APK 经协议 v1 启动合成样本，实测右上角悬浮球展开常用按键条、自动收起、打开设置及启用默认关闭的调试信息。左上角显示帧率、tick 耗时、队列长度、视图尺寸和启动设置。未验证拖动、竖向布局、跨启动持久化及实际游戏操作；不代表村正或 TYN 扫描验证通过。
- 之后设置面板里的调试开关已移除，改由[系统属性指令](launch-protocol.md#调试模式仅限开发)开启（`DebugSwitchTest` 覆盖取值与读取失败）。非 root 可读写依据是 AOSP `android-15.0.0_r1` 的 sepolicy（shell 可写、应用可读 `debug_prop`）；指令开启尚未在设备上实测。

### 边界

- 不代表 CHAOS;HEAD NOAH 游戏兼容。需要匹配 NPA + AFS 版本的游戏目录、上游可读的 `nss/boot.nss` 与版本信息继续验证。未测真机 Vulkan 1.1+ 核心入口、双后端同时不可用或正式签名。
- 槽位存档是宿主自己的快照格式，与 Windows 原版不通用；脚本内容变化后旧档会被拒绝。
- Android 静态图走 StbImageSharp。音频与视频已接通，但听感和完整剧情没有验证。
