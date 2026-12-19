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
| SETTINGS_JSON | String | 可选，JSON 对象 |

后四项预留，本版忽略，不影响运行参数。没有调用方指定的可写目录：
宿主以规范游戏路径派生 UUID，使用 files/runtime/UUID 作为工作目录与只读游戏的存档回退位置。
通常存档位于游戏根目录 `savedata/N2System/<profile-id>/`，首个 profile 为 `savedata/N2System/ch-noah/`。
游戏目录不可写时使用工作目录内的 `savedata/<profile-id>/`，不要把私有目录当缓存清理。不迁移未发布的旧宿主目录。
profile 与识别规则只来自宿主的 profile 表（`engine/nitrosharp/profiles.json`，打包为 APK 资产），
不再读取旧的自定义配置文件。运行库入口改名不影响 Android 协议。
首次启动须在系统设置允许所有文件访问；授权后返回继续。启动失败提示错误，不发送隐式 MAIN。

调试已核验的模拟器（PowerShell，调用前给 adb 设置超时）：

```powershell
adb -s $serial shell am start -W -n com.tyranor.next.n2system/.N2SystemLaunchActivity -a com.tyranor.next.n2system.action.RUN --ei com.tyranor.next.extra.PROTOCOL_VERSION 1 --es com.tyranor.next.extra.ENGINE n2system --es com.tyranor.next.extra.GAME_DIR /sdcard/Download/n2/host_smoke
```

TYN 识别建议：读取已安装宿主的 profile 资产，按 `detect.allOf`（精确大小写）命中 profile，
`detect.noneOf` 命中的目录不算该 profile；规则重叠时按「暂不支持」处理。
扫描规则与主 App 注册不在本仓库。
