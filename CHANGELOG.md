# Changelog

## 0.1.1（versionCode 2，2026-12-24）

- 修复在 Android 17 真机上启动任何游戏都立即退出、提示 `UnsatisfiedLinkError: dlopen failed: cannot find "libn2system.so" …`：`libn2system.so` 没有写入 `DT_SONAME`，系统链接器无法解析 `libtyn_n2.so` 对它的符号版本要求。
- `tools/nitrosharp/check-apk.py` 增加检查：被包内其他库链接的库，`SONAME` 必须等于文件名。

## 0.1.0（versionCode 1，2026-12-23）

首个正式版本：给 Tyranor Next 用的 N2System 引擎外置宿主 APK（`Tyranor-Next-N2System.apk`，Android 11 及以上、arm64-v8a），使用本项目独立的正式签名。宿主没有桌面入口，由 TYN 按显式 Intent 拉起。装过开发构建（debug 签名）的设备需先卸载再安装；游戏目录 `savedata/` 里的存档不受影响，回退到宿主私有目录的存档会随卸载清除，请先备份。各作品的验证程度不同，以下面的记录和 [验证范围](docs/validation.md) 为准。

- 引擎换为 [CommitteeOfZero/nitrosharp](https://github.com/CommitteeOfZero/nitrosharp) 的源码分叉，固定上游提交 `e3869842bb5bdd5ed95344027297620cd54454a6`。源码直接维护在 `engine/nitrosharp/`，不维护补丁序列，构建时不检出引擎；上游同步用 `git cherry-pick -Xsubtree=engine/nitrosharp`，记录在 `engine/nitrosharp/source-lock.json`。
- profile `ch-noah`（Chaos;Head Noah，NPA + AFS 档案）**未验证**：缺少真实游戏样本。
- profile `muramasa`（装甲恶鬼村正，GBK、NPA 只读解密）：在 MuMu 手机与平板布局走通主要流程，含真实选项、片头影片和一个坏结局，详见 docs/validation.md。
- profile `muramasa-jyanen`（邪念篇，`npa-muramasa-jyanen`）：MuMu 上走通真实选项、剧情影片、两个结局和片尾，详见 docs/validation.md。
- 新增 PK2 档案与 NPS 脚本（NSS 之前的标签脚本）支持，profile `kikokugai-2002`（鬼哭街 2002 原版；日文脚本，游戏目录里有 `script.chs` 时自动加载 GBK 汉化）。标题、菜单、存读档和片尾由内置脚本代替原 exe；没有做 CG 与音乐鉴赏。验证范围见 docs/validation.md。
- profile `kikokugai`（鬼哭街重置版汉化，`npa-kikokugai`）：MuMu 上走通剧情影片、主线和片尾，详见 docs/validation.md。
- profile `demonbane`（斩魔大圣，朝花夕拾汉化版，`npa-demonbane`）：MuMu 上走通真实选项、剧情影片和一个坏结局，详见 docs/validation.md。
- 修复脚本笔误（`function X();`、无括号函数、`else(){`、同行多余的 `)`）导致后续内容整段丢失，直接调用死循环进程体卡住剧情，进出设定后标题按钮失灵（`Stop` 过的进程再 `Start` 时从头运行），从未赋值的变量拼进路径变成 `0`。
- 补上 `Substr`、`Strlen`、`WaitFade`，`Strstr` 返回位置；接受 `@-1000` 这样的整数参数和大写的 `RANDOM`；修复循环音频回绕裁剪越界导致该路声音中断。
- 修复对话文字与翻页图标画在屏幕左上角、选项文字偏出左边缘且点不中、对白里成对花括号内的裸词让脚本余下部分丢失。
- 修复同级运算从右往左算（`a-b-c` 算成 `a-(b-c)`，`a/b*c` 同理），`&&` 现在先于 `||`；接受 `else[` 这种写错的花括号和清空数组的 `$x=[]`，斩魔大圣的 `extra_cglibrary.nss` 不再有解析错误。
- 实现 `SoundEffect`（按 DirectSound 的房间预设名加混响，以及 `Chorus`、`Echo`，随存档保存）和 `SetColor`（给画面上的图片染色）；`EndScene` 作为内建接受，脚本自己定义了同名函数时调用脚本的。
- 快进时每页文字整页显示，不再只露出开头几个字；正常阅读和自动播放仍逐字显示。
- 修复在 x86 模拟器的 ARM 转译环境里随机冻屏、图片偶发解码失败：GC 暂停线程用的实时信号会破坏被打断线程的现场，这类设备上不再发送，真机行为不变。
- 实现镜头（`CreateCamera`／`MoveCamera`，图层优先级即深度）、`CreateEffect` 的 Drop、Rain、Lens，`DrawEffect` 的波形、涟漪和碎裂，`CreateStencil`，以及 `ClearScore`；镜头、遮罩和特效随存档保存。
- 修复鉴赏菜单缺图标（数组里的裸词被当成同名变量）、选项首字压在选项条尖角上、跳过影片时的 `ChannelClosedException`、折叠屏展开或分屏时游戏从头启动。
- 修复循环 BGM 淡入后被删除导致剧情没有背景音乐、片尾字幕一闪而过且片尾曲被暂停、`if(!$变量)` 对已有内容的字符串误判（邪念篇路线 1 因此走不下去）。
- 修复换场或跳过后立绘残留到后面的画面乃至标题：通配删除只跳过自身加锁的对象，不再把加锁容器里的内容一并保留；`Disused` 标志随存档保存。
- 修复删除或重建后的立绘仍被 `WaitAction(@…)` 等到而卡住剧情、按 Shift-JIS 命名的影片在 GBK 脚本里找不到、大小写不同的脚本名导致退出、选项竖排文字偏出选项条、调试信息层显示不全。
- 修复 `case $变量` 选项点不中、`WaitPlay` 等待循环 BGM、立绘解码失败后闪退、带空格的 `<RUBY text>` 导致退出。
- 引擎补齐官方界面、对话与回看、脚本容错；声音改用 OpenAL Soft，加入视频播放，媒体库固定 FFmpeg 4.4.6；返回键按当前画面分流。
- 修复压缩后长度恰好等于原文件的 NPA 条目读不出图片、第二次起键盘选不了选项（焦点停在快捷按钮上）；引擎进程的 stderr 转入 logcat。
- 识别规则用 `detect.allOf` 与可选的 `detect.noneOf`，条目按精确大小写匹配；`tools/nitrosharp/test-profiles.py` 校验格式与不同 profile 之间的歧义。
- 存档优先写入 `savedata/N2System/ch-noah/`，不可写时回退宿主私有目录；存读档由游戏官方界面驱动，保存脚本与画面快照，覆盖时保留一代 `.bak`，启动时不再自动续玩。移除旧的自定义配置读取路径。
- 新增 Android 11+ ARM64 外置宿主，接入标准启动协议 v1（包名、Action、extras 与校验规则不变）。
- 启动时从 `SETTINGS_JSON` 读取画面拉伸、目标帧率、手柄 A/B 互换与渲染后端偏好，缺省保持旧行为，详见[启动协议](docs/launch-protocol.md)。
- 增加应用图标（矢量自适应图标，含圆形适配与单色主题层）；不新增桌面入口。
- 新增 NativeAOT 构建、JNI 帧显示、横屏沉浸模式、触摸、返回键和手柄按键映射、后台暂停及恢复。
- 新增宿主自带的屏幕按键悬浮层（`TouchControls`、`TouchKeys`、`TouchPrefs`）：可拖动悬浮球、两页按键条、透明度／大小／展开方向／提示／淡出／自动收起等设置，按设备持久化；只投递引擎默认输入表真正绑定的键，暂停与收起时释放按键，不覆盖游戏触摸、不替代原版菜单、不新增协议字段。
- 新增调试模式：玩家默认关闭且无界面入口，仅开发时用 `adb shell setprop debug.tyranor.n2system 1` 开启；开启后的调试信息层只显示宿主实测的帧率、tick 耗时、队列与视图尺寸，不伪造指标，也不改变游戏状态。
- Vulkan 内存需求查询按核心、KHR 顺序查找，均不可用时转 OpenGL ES 3。提供启动协议测试、引擎单测、归档冒烟及 APK 构建检查。设备结论见 docs/validation.md。
