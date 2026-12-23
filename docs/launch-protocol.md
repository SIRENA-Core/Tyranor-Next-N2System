# TYN 启动协议 v1

主 App 在 ExternalEngineModule 中注册 id `n2system`，用显式 Intent：
包名 `com.tyranor.next.n2system`，组件 `.N2SystemLaunchActivity`，action
`com.tyranor.next.n2system.action.RUN`。仅这个入口导出，无桌面图标。
若主 App 要查询是否已安装，记得将包名放入 manifest 的 queries。

所有键加前缀 `com.tyranor.next.extra.`。不使用私有前缀或旧协议。

| 键 | 类型 | 约定 |
| --- | --- | --- |
| PROTOCOL_VERSION | Int | 必填 1。高于 1 提示更新，其他值拒绝 |
| ENGINE | String | 必填 n2system |
| GAME_DIR | String | 必填，游戏根目录的共享存储绝对路径，不接受 content URI、Android/data 或 Android/obb |
| GAME_ID | String | 可选，主 App 的游戏标识；不用于拼路径 |
| GAME_NAME | String | 可选，展示标题 |
| LOCALE | String | 可选，BCP 47 界面语言 |
| SETTINGS_JSON | String | 可选，扁平 JSON 对象，见下文 |

仍是这七个标准 extra、协议版本 1，不新增键。GAME_ID、GAME_NAME、LOCALE 本版预留忽略，不影响运行参数。
SETTINGS_JSON 由主 App 传入，单游戏设置与全局设置的合并由 TYN 完成；
宿主只解析本次启动收到的对象，不读取、不落盘任何配置文件。
TYN 52f93d61 固定发 `{}`。没有调用方指定的可写目录：
宿主以规范游戏路径派生 UUID，使用 files/runtime/UUID 作为工作目录与只读游戏的存档回退位置。
通常存档位于游戏根目录 `savedata/N2System/<profile-id>/`，首个 profile 为 `savedata/N2System/ch-noah/`。
游戏目录不可写时使用工作目录内的 `savedata/<profile-id>/`，不要把私有目录当缓存清理。不迁移未发布的旧宿主目录。
profile 与识别规则只来自宿主的 profile 表（`engine/nitrosharp/profiles.json`，打包为 APK 资产），
不再读取旧的自定义配置文件。运行库入口改名不影响 Android 协议。
首次启动须在系统设置允许所有文件访问；授权后返回继续。启动失败提示错误，不发送隐式 MAIN。

## SETTINGS_JSON

值是一个**扁平** JSON 对象，不支持嵌套对象或数组。整体按下列情况一律取全部默认值：
缺失、不是字符串、空串、JSON 非法、顶层不是对象、或长度超过 4096 个 UTF-16 code unit。
未知键忽略；某个键的类型或值不合规时只有该键回默认值，不影响其他键。
不做强制转换：`"true"` 不是布尔，`"60"`、`60.0` 不是 JSON 整数字面量，`"AUTO"` 不等于 `auto`。

| 键 | 类型 | 默认 | 取值 |
| --- | --- | --- | --- |
| stretch | Bool | false | false：等比缩放居中，留黑边；true：拉伸铺满画面，触摸坐标按实际视图映射 |
| fpsLimit | Int | 60 | JSON 整数字面量，只接受 15、30、45、60；是目标帧率，不保证达到 |
| swapConfirmCancel | Bool | false | true 时只交换手柄 A/B 的确认与取消；触摸操作和系统按键不变 |
| renderBackend | String | auto | 精确小写 `auto` 或 `gles`。auto：优先 Vulkan，不可用再 GLES3；gles：优先 GLES3，失败再回 Vulkan |

同一游戏再次启动时按新对象整体替换设置，缺少的键恢复默认值。画面、帧率和按键在原会话生效；
更改后端偏好会重建游戏会话，未保存进度可能丢失。仅创建设备失败时尝试另一后端，不重试脚本错误。
设置只影响画面、帧率、手柄映射与渲染后端，不参与 profile 识别与选择，
也不改变存档位置和存档内容。

正例（全部合规，取 stretch=false、fpsLimit=30、swapConfirmCancel=true、renderBackend=auto）：

```json
{"stretch": false, "fpsLimit": 30, "swapConfirmCancel": true, "renderBackend": "auto"}
```

部分合规的例：`{"fpsLimit": 45, "renderBackend": "vulkan"}` → fpsLimit 取 45，renderBackend 因为不是 `auto`/`gles` 回默认 auto。

反例（均不报错，逐键或整体回默认）：

```text
缺失、非字符串、""、"{"、"[]"、"null"   → 全部默认
超过 4096 个 UTF-16 code unit          → 全部默认
{"stretch": "true"}                    → stretch=false
{"fpsLimit": 24}、{"fpsLimit": 60.0}、{"fpsLimit": "60"} → fpsLimit=60
{"swapConfirmCancel": 1}              → swapConfirmCancel=false
{"renderBackend": "AUTO"}、{"renderBackend": ""} → renderBackend=auto
{"unknownKey": 1, "fpsLimit": 15}     → 未知键忽略，fpsLimit=15
```

以下示例仅用于已核验 serial、已设置命令超时的模拟器（PowerShell 7.3+）。
可在日志中对照 `TYN-N2` 的 `Settings:` 与引擎实际的 `backend=`，不要把偏好当成最终选择。

```powershell
adb -s $serial shell am start -W -n com.tyranor.next.n2system/.N2SystemLaunchActivity -a com.tyranor.next.n2system.action.RUN --ei com.tyranor.next.extra.PROTOCOL_VERSION 1 --es com.tyranor.next.extra.ENGINE n2system --es com.tyranor.next.extra.GAME_DIR /sdcard/Download/n2/host_smoke
# 给设备 shell 保留外层单引号，避免 JSON 的双引号被去除
$json = '{"stretch":true,"fpsLimit":45,"swapConfirmCancel":false,"renderBackend":"gles"}'
adb -s $serial shell am start -W -n com.tyranor.next.n2system/.N2SystemLaunchActivity -a com.tyranor.next.n2system.action.RUN --ei com.tyranor.next.extra.PROTOCOL_VERSION 1 --es com.tyranor.next.extra.ENGINE n2system --es com.tyranor.next.extra.GAME_DIR /sdcard/Download/n2/host_smoke --es com.tyranor.next.extra.SETTINGS_JSON "'$json'"
```

## 调试模式（仅限开发）

调试模式供开发者推进引擎兼容使用。玩家游玩时默认关闭，应用界面里没有任何开启入口；
旧版本在 `SharedPreferences` 里记下的 `debug` 键不再读取。它不是启动协议的一部分：
不新增 extra 或组件，`SETTINGS_JSON` 也不能开启。

开关是系统属性 `debug.tyranor.n2system`，`adb shell` 无需 root 即可写入：

```powershell
adb -s $serial shell setprop debug.tyranor.n2system 1   # 开启
adb -s $serial shell getprop debug.tyranor.n2system     # 核对，应输出 1
adb -s $serial shell setprop debug.tyranor.n2system 0   # 关闭
```

- 只有值恰好为 `1` 才开启；未设置、其他值或读取失败都视为关闭。
- 游戏页面每次回到前台时读取。先设置再启动游戏；已在运行时，设置后切到后台再切回。
- 设备重启后属性清空，需要重新设置。
- 核对：logcat 的 `TYN-N2` 标签输出 `Debug mode: on` 或 `off`，开启时画面左下角显示调试信息层
  （实测帧率、tick 耗时、输入队列长度、视图尺寸和启动设置）。

推进引擎兼容或测试游戏流程时必须开启，见 [AGENTS.md](../AGENTS.md)。

TYN 识别建议：读取已安装宿主的 profile 资产，按 `detect.allOf`（精确大小写）命中 profile，
`detect.noneOf` 命中的目录不算该 profile；规则重叠时按「暂不支持」处理。
扫描规则与主 App 注册不在本仓库。
