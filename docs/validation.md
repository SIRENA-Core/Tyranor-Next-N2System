# 验证记录

## 0.1.0（未发布）· NitroSharp rebuild e3869842

### 构建和测试

- 在 D 盘 WSL2 Ubuntu 24.04 用 .NET SDK 10.0.405、NDK 28.0.13004108 编译 linux-bionic-arm64 NativeAOT 与 JNI。复用本机此前由 media.sh 生成的 FreeType、OpenAL Soft 和 FFmpeg 共享库；不是从空缓存全量重建。
- Windows Gradle 串行生成 debug 和未签名 release。LaunchRequest 测试通过。两包的 arm64-v8a、5 个共享库、16 KiB LOAD 对齐、许可和 tyn/profiles.json 资产检查通过。
- `python tools/nitrosharp/test-profiles.py`：11 项通过，含来源、快照、必需/排除文件和两条规则合并后同时命中的反例。
- Linux 在上游原样导入和移植后各跑两套单测。NitroSharp.Tests 68/69，NitroSharp.NsScript.Tests 5589/5590。失败与原始提交一致：
  - `EntityQueryTests.InvalidQueriesDoNotParse(query: "foo/")`
  - `LexerTests.ValidIdentifier(text: "bg165_03_3_O-FRONT見上げ_a")`
- 在 Linux SDK 环境执行 `python3 tools/nitrosharp/test-upstream.py`。CI 按完整用例名比对这两个已知失败，不跳过执行；若上游修复，删除对应例外。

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

### 边界

- 不代表 CHAOS;HEAD NOAH 游戏兼容。需要匹配 NPA + AFS 版本的游戏目录、上游可读的 `nss/boot.nss` 与版本信息继续验证。未测真机 Vulkan 1.1+ 核心入口、双后端同时不可用或正式签名。
- 进度记录只重放线性 WaitKey 的已接受推进，不是完整 VM 快照或原版存档。脚本变更、计时、随机数、分支或超长流程不保证可恢复。
- 沿用上游非 Windows 的空音频设备；Android 静态图走 StbImageSharp。随包有媒体库不代表音频、视频或完整剧情已打通。
