# Tyranor Next · N2System

为 [Tyranor Next](https://github.com/SIRENA-Core/Tyranor-Next)（TYN）提供独立的 Android 外置宿主，用于运行 Nitroplus N2System 视觉小说。

| | |
| --- | --- |
| 当前版本 | 0.1.1（versionCode 2）· [下载](https://github.com/SIRENA-Core/Tyranor-Next-N2System/releases/latest) |
| 系统要求 | Android 11 及以上、arm64-v8a；优先 Vulkan，备用 OpenGL ES 3 |
| 启动方式 | [标准 Intent v1](docs/launch-protocol.md)，无桌面入口 |
| 构建与记录 | [验证范围](docs/validation.md) · [移植指南](docs/porting-guide.md) · [变更记录](CHANGELOG.md) |

## 引擎来源

引擎是 [CommitteeOfZero/nitrosharp](https://github.com/CommitteeOfZero/nitrosharp)（N2System 的开源重实现）的源码分叉，固定上游提交 `e3869842bb5bdd5ed95344027297620cd54454a6`，记录在 [`engine/nitrosharp/source-lock.json`](engine/nitrosharp/source-lock.json)。

源码直接放在 `engine/nitrosharp/` 下，在本仓库内修改和构建：不维护补丁序列，也不在构建时检出引擎。许可与版权声明见 [LICENSE](LICENSE) 与 [NOTICE.md](NOTICE.md)。

上游同步用 `git cherry-pick -Xsubtree=engine/nitrosharp <上游提交>`，单独成一个提交说明同步范围，并把 `source-lock.json` 的固定提交改到新版本；冲突按功能在本仓库解决，不整份替换。

## 使用和兼容范围

`ch-noah` 与上游相同，需已有解出的 `nss/boot.nss`，并保留原始 `nss.npa` 供启动器扫描；其余 profile 直接从 `nss.npa`（鬼哭街 2002 是 `SCRIPT.PK2`，游戏目录里有 `script.chs` 时改读它）读脚本，不用解包。其他 NPA、PK2 与 AFS 档案原样保留，放在宿主能读取的共享存储中。首次启动按系统提示允许访问文件。不要把游戏放在其他应用的 Android/data 或 Android/obb 目录。

- 现成汉化按其说明放入游戏目录，支持只读解密标准归档，不额外转换、不制作补丁，不执行 Windows DLL。
- 存档写到游戏根目录的 `savedata/N2System/<profile-id>/`，不可写时回退到宿主私有目录。存读档由游戏脚本的官方界面驱动：快照包含脚本变量与数组、线程、实体树和缩略图，`#` 标记单独存为全槽共享数据；写入为临时文件后替换，保留一代 `.bak`。脚本内容变化后旧档会被拒绝读取。启动时不再自动续玩，需在游戏内读档。卸载前请备份私有存档。
- 声音用 OpenAL Soft 输出，音视频解码用 FFmpeg 4.4.6。MuMu 上确认过有音频流、片头影片能播能跳过，实际听感还没人核对。
- 横屏全屏，按游戏原始比例居中。点按对应鼠标左键，回看支持手指滑动。返回键：正文打开游戏官方菜单，菜单、设定、存读档、回看里只关当前层，标题和选项画面走游戏自身逻辑。手柄未测。

### 屏幕按键与调试模式

宿主自带一层悬浮控制（`TouchControls`／`TouchKeys`／`TouchPrefs`），给没有键盘的触屏设备补上够不到的操作，只往游戏投递真实按键，不改引擎、不替代原版菜单、不新增协议字段。

- 右上角一个可拖动的悬浮球，点开是一行按键条：常用（Enter／Space／Esc／Bksp／KP-Ent／M 菜单）、菜单（M 菜单／S 存档／L 读档／B 回看／A 自动／N 快进／Q 快存／P 快读／C 设定）与方向（↑↓←→／Enter／Esc），页名按钮循环翻页。展开方向可改横排或竖排，超出一屏时在条内滚动。
- 只列宿主真的能送达的键：每个键都是引擎默认输入表绑定的动作（确认、返回、方向），或游戏脚本用 `SetShortcut` 注册的字母键（打开游戏自己的界面，脚本没注册则无反应）；引擎没有绑定或从不读取的键（功能键、滚轮、肩键等）不会出现在条上，避免按了没反应的假按钮。
- 设置面板：透明度、大小、展开方向、按键提示、空闲淡出、自动收起、重置位置。选择存在宿主自己的 `SharedPreferences`（按设备，不按游戏），不进游戏目录、不进存档，也不读 `SETTINGS_JSON`。
- 只有这些视图本身接收触摸，其余位置仍直达游戏；暂停、失焦或收起按键条时统一释放已投递的按键，不会卡键。
- 调试模式面向开发者推进兼容：玩家游玩默认关闭，界面上没有入口，只能按[启动协议的调试模式指令](docs/launch-protocol.md#调试模式仅限开发)开启。开启后在画面上显示宿主实测的帧率、每帧 tick 耗时、输入队列长度、实际视图与容器尺寸以及本次启动的设置摘要。它不是引擎调试菜单，也不能修改游戏状态；引擎侧真正的调试能力（跳转、回退、解锁）需要引擎配合，尚未提供。
- 宿主的 profile 表是唯一的识别与启动白名单，不再读取旧的自定义配置。

## 支持的游戏

| profile | 游戏 | 档案 | 状态 |
| --- | --- | --- | --- |
| `ch-noah` | Chaos;Head Noah | NPA + AFS | **未验证**：仅合成目录测试，未测真实发行版 |
| `muramasa` | 装甲恶鬼村正 / Full Metal Daemon: Muramasa / 装甲悪鬼村正 | NPA（GBK 中文版） | **部分验证**：MuMu 手机与平板布局走通选项、片头影片和一个坏结局，未完整通关、未经 TYN 扫描 |
| `muramasa-jyanen` | 装甲恶鬼村正 邪念篇 / Full Metal Daemon: Muramasa Jyanen-hen / 装甲悪鬼村正 邪念編 | NPA（GBK 中文版） | **部分验证**：MuMu 上走通选项、剧情影片和两个结局，未经 TYN 扫描 |
| `kikokugai-2002` | 鬼哭街 / Kikokugai: The Cyber Slayer / 鬼哭街（2002 原版） | PK2（NPS 脚本；日文 Shift-JIS，有 `script.chs` 时自动加载 GBK 汉化） | **部分验证**：妹乃萌汉化版在 MuMu 上从新游戏快进到片尾并回到标题，存读档与平板布局正常；日文版只在无头环境跑过，未上设备；未经 TYN 扫描 |
| `kikokugai` | 鬼哭街（重置版） / Kikokugai - The Cyber Slayer / 鬼哭街 | NPA（GBK 中文版） | **部分验证**：MuMu 上分两段走完主线到片尾，含剧情影片；本作没有剧情选项，未经 TYN 扫描 |
| `demonbane` | 斩魔大圣 Demonbane / Demonbane / 斬魔大聖デモンベイン | NPA（GBK 朝花夕拾汉化版） | **部分验证**：MuMu 上走通选项、剧情影片和一个坏结局，未经 TYN 扫描 |
| — | CHAOS;HEAD（初版） | — | 仅待适配，尚未建 profile |

`muramasa` 在 MuMu 实例 1（Android 15，非真机）上的情况：

- 走通：标题、官方设定、鉴赏进出、正文翻页与等待图标、官方菜单、回看与滑动、官方界面存读档（含冷启动从标题读档）、返回键分流、片头影片播放与跳过、第二至四章的真实选项、坏结局后回到标题。鉴赏、影片和滑块拖动只在手机布局测过。长流程中途重启过进程，靠快速存档续跑。
- 未验证：声音的实际听感、手柄、真机、好结局；随机冻屏修复后没有再做长时间设备实跑。
- 已知遗留：脚本指定的“黑体”回退到 Noto。

`muramasa-jyanen` 在 MuMu 实例 0（Android 15，ARM 转译，非真机）上走通了路线与角色选择、剧情影片、两条路线的结局和片尾、存读档与平板布局；声音听感和真机未验证，`mad199` 与 `mad310`～`mad313` 分支没有走。

`kikokugai` 在 MuMu 实例 1（Android 15，非真机）上走通了标题、官方设定、剧情影片、主线、片尾和画像阅览。本作脚本没有注册快进快捷键，悬浮条的 `N` 在这部作品里无反应；存读档、音乐鉴赏、章节选择、平板布局、声音听感和真机未验证。

`demonbane` 在 MuMu 实例 3（Android 15，ARM 转译，非真机）上从新游戏快进到瑠璃线坏结局并回到标题，经过 12 个真实选项和一段剧情影片。其余路线、存读档、EXTRA 鉴赏、平板布局、声音听感和真机未验证。

`kikokugai-2002` 配妹乃萌汉化组 `script.chs`，在 MuMu 实例 0（Android 15，ARM 转译，非真机）上走通了全部脚本、片尾和存读档（当时汉化版还是单独的 profile）；没有做 CG 与音乐鉴赏，声音听感和真机未验证。

逐项记录见 [验证范围](docs/validation.md)。

profile 的识别规则用 `detect.allOf` 列出游戏目录里必须存在的条目，可选的 `detect.noneOf` 排除与相邻作品重合的目录；两者都是相对游戏目录的路径，按精确大小写匹配。新增或修改 profile 后跑 `python tools/nitrosharp/test-profiles.py`。

## 仓库结构与构建

- `engine/nitrosharp/src/`：脚本编译器、虚拟机、渲染、媒体与引擎单测；`engine/nitrosharp/profiles.json`：profile 表与识别规则。
- `engine/nitrosharp/host-apk/`：Android 入口、SurfaceView、JNI 与资源；`engine/nitrosharp/host-build/`：NativeAOT 导出、离屏窗口和进度恢复。
- `tools/nitrosharp/`：构建、profile 校验与 APK 检查脚本。
- `docs/`：启动协议、移植指南与验证记录。

需要 JDK 17、Android SDK 36 / Build Tools 36.0.0，以及 Linux x86_64 侧的 .NET SDK 10.0.405、NDK 28.0.13004108、CMake 3.31、Ninja、spirv-cross、make、tar、curl、Python 3 和 C/C++ 编译工具。安装、缓存和临时目录放在 D 盘；原生库在 WSL2 构建，Gradle 在 Windows 构建且串行。

```powershell
pwsh -File tools/nitrosharp/build-android.ps1
python tools/nitrosharp/test-profiles.py
```

上游 Linux 单测基线与限制见 [验证范围](docs/validation.md)。产物在 `engine/nitrosharp/host-apk/app/build/outputs/apk/` 下：debug 包可供测试，本地和 CI 普通构建的 release 包未签名。仓库不含游戏、汉化或正式签名。

发版：改好 `versionCode`、`versionName` 和 CHANGELOG 版本段后，在 `main` 上手动触发 `NitroSharp host tools` 工作流并填写 `release_tag`。工作流用仓库 Secrets 签名、核对证书指纹并创建 GitHub Release。许可见 [LICENSE](LICENSE) 和 [NOTICE.md](NOTICE.md)。
## 许可证

本项目基于 **GNU General Public License v3.0 或更新版本** 发布（GPL-3.0-or-later），详见 [LICENSE](LICENSE)。
