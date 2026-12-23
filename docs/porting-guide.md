# 移植指南

新增或修复 N2System 作品的流程。与 [AGENTS.md](../AGENTS.md) 的仓库规则一起看。

## 上游与源码

- 引擎是 [CommitteeOfZero/nitrosharp](https://github.com/CommitteeOfZero/nitrosharp) 的源码分叉，固定提交在 `engine/nitrosharp/source-lock.json`。
- 直接改 `engine/nitrosharp/`，不维护补丁序列，构建时不检出引擎。
- 同步上游：先运行 `git fetch https://github.com/CommitteeOfZero/nitrosharp.git rebuild`，按 `git log --reverse --oneline <旧 revision>..FETCH_HEAD` 核对范围，再按顺序执行 `git cherry-pick -Xsubtree=engine/nitrosharp <上游提交>`（只挑普通提交；合并提交单独核对父线），冲突在本仓库按功能解决；同步单独成一个提交，更新 `source-lock.json`，并说明被上游吸收或改写的本地改动。
- 上游已有的通用问题优先向上游提 PR；上游吸收后本地删除重复实现。

## 加一个 profile

1. 在 `engine/nitrosharp/profiles.json` 的 `profiles` 里新增条目，写启动脚本、挂载点与产品信息。挂载点按游戏实际档案写（NPA 用 `system.npa`、`cg.npa` 这类，AFS 用 `bgm.afs`、`voice.afs` 加对应的 `.ini` 文件名表）。
2. 写 `detect`：`allOf` 是游戏目录里必须存在的条目，`noneOf` 用来排除与相邻作品重合的目录（例如续作的同名档案）。条目相对游戏目录、按精确大小写、最多一层子目录、不含 `.`／`..`／空段。
3. 保留上游默认行为；新行为只通过可选字段开启。当前 `designResolution`、`font.family`、`font.size`、`dev.mounts`、`startupScript` 传给 GameProfile。脚本编码 `encoding` 缺省为 `shift_jis`，也可选 `utf-8`、`gbk`；`encryption` 缺省为 `none`，可选 `npa-muramasa`、`npa-muramasa-jyanen`（邪念篇）、`npa-kikokugai`（鬼哭街重置版）、`npa-demonbane`（斩魔大圣）；都是标准只读解密 + zlib 解压，差别在 16 字节的顺序表，鬼哭街的条目名密钥也不同；`archives` 支持 npa/afs/pk2。挂载 `nss` 时脚本可从档案读取，物理 `nss/` 散文件优先。profile 的 `vertical` 仍须为 false，设 true 会被宿主拒绝（脚本用 `@` 字体写的竖排文字由引擎处理，与这个字段无关）。
4. 运行 `python tools/nitrosharp/test-profiles.py --update` 并审查快照差异，再跑 `python tools/nitrosharp/test-profiles.py`：检查格式、路径规则，以及任意两个 profile 不会同时命中同一个目录。规则重叠时给已有规则补 `noneOf`，不要让两个 profile 抢同一个目录。
5. 存档路径固定为 `savedata/N2System/<profile-id>/`，不可写时回退宿主私有目录；每个槽位一个目录（`NNNN/save.dat` 与脚本写的 `*.npf`），覆盖时保留一代 `.bak`。改存档逻辑要覆盖损坏文件、只读回退和备份。

## 脚本里的内建函数

- 新增内建时加到 `BuiltInFunction` 末尾，并在分发器里登记。多数内建优先于脚本里的同名函数；早期作品可能自己定义了后来的内建（斩魔大圣有 `function EndScene()`），这类要写进 `WellKnownSymbols.YieldsToScript`，让脚本自己的定义优先。
- 二元运算同级从左往右算，`&&` 先于 `||`，赋值从右往左。
- `SoundEffect` 经 OpenAL 的 EFX 扩展实现，设备不支持时照常播放原声。

## NPS 作品

NSS 之前的 Nitro+ 作品用 NPS：一整段正文夹着 `<background>`、`<bustup>`、`<wipe>`、`<k>` 这类标签，标题、菜单、存档和片尾都写在 exe 里。profile 里有 `nps` 对象时按这套处理（`NitroSharp.Rebuild/Nps/`）：

- `Pk2File` 读 `ARCV` 容器（文件名表、`INDX`、`DATA`；脚本是 zlib，图片和声音原样存放，没有加密）。文件名固定按 Shift-JIS 解码，与 `encoding` 无关；`encoding` 只管正文。
- `NpsTranslator` 在脚本第一次被请求时把 `.nps` 转成 NSS，`Nps/Scripts/*.nss` 是内置的系统脚本，代替原 exe 的界面。时间单位是 0.1 秒；画面改动到下一个 `<wipe>` 才出现；正文连续排，窗口满了才换页，源文件里的换行不算。
- 挂载条目带 `encoding`（可再带 `font.family`）时是可选的覆盖档案，通常是汉化脚本：游戏目录里有它就替换同名挂载点并按它的编码读正文，没有就忽略。切换后旧存档因脚本内容变化而被拒绝读取。
- 挂载点固定为 `image`、`sound`、`nss`；文本窗位置读 `nss` 里的 `textbox.ini`。`nps` 对象写首个脚本、标题图与按钮坐标、片尾图片顺序，名字不带扩展名。
- 汉化脚本批量换字时会误伤文件名。找不到文件时，取档案里字节数相同、相同字节最多（至少三分之一）且唯一的一个；日文脚本不做这个匹配。
- `<movie>` 按原 exe 的行为忽略。

## 构建与测试

- Android 整包：`pwsh -File tools/nitrosharp/build-android.ps1`。它在 WSL2 里跑 `build-native.sh`（着色器、`linux-bionic-arm64` NativeAOT、媒体库、JNI），再在 Windows 上用 Gradle 打 debug 与未签名 release，并跑 `check-apk.py`。
- `host-build/suspend.c` 用 `--wrap=pthread_kill` 链进 `libn2system.so`：设备是 x86（ARM 转译）时丢弃 NativeAOT 的 GC 抢占信号 `SIGRTMIN`，线程改在下一次 P/Invoke 或分配时停下。升级 .NET 后要确认运行时仍用这个信号，否则模拟器上会重新出现随机冻屏和内存损坏。
- 媒体库由 `tools/nitrosharp/media.sh` 构建：FFmpeg 4.4.6（含 `mpegvideo` 解复用器）、FreeType、OpenAL Soft。FFmpeg 版本必须跟 `third_party/FFmpeg.AutoGen` 的 4.4 结构布局一致，换大版本会在运行时出错，单测发现不了。改过 `media.sh` 后必须重编，不能沿用旧库；没改时可设环境变量 `N2_REUSE_MEDIA=1`（经 `WSLENV` 传进 WSL）复用。
- 仅改 Java 且复用本次原生库时加 `-ApkOnly`。
- 单测：在 Linux SDK 环境跑 `python3 tools/nitrosharp/test-upstream.py`。
- 真实解码用例（`NitroSharp.Tests/RealMedia/`）默认不编译。在 `engine/nitrosharp/src/NitroSharp.Tests` 里跑 `dotnet test -c Release -m:2 -p:N2RealMedia=true`，运行时要能加载 x86-64 的 FFmpeg 4.4 与 OpenAL Soft 共享库（用 `LD_LIBRARY_PATH` 指过去，没有声卡时设 `ALSOFT_DRIVERS=null`）。仓库不带构建这套 x86-64 库的脚本，配置可参照 `media.sh`。

## 验证

- 只把真实设备或模拟器上的运行结果当作兼容性证据。模拟器（MuMu 等）要注明「不是真机」。
- 经 TYN 扫描并成功进入后才列为已验证样本，记录系统、架构、宿主版本、输入方式、存档与冷启动读档。
- 标测试发行版或汉化组与推进范围，三语标题按中文名 / 英文名 / 日文名。
- 编译通过不等于兼容；没有实测的部分写「未验证」。
- 不提交游戏数据、存档、密钥或用户路径配置。

## 边界

- 支持现成汉化与档案解密读取，不制作、不内置、不转换补丁。
- 不写作品特判：行为差异挂在 profile 字段或指令集判断后面，默认值保持既有 profile 的表现。
- 启动协议见 [launch-protocol.md](launch-protocol.md)，包名、Action、extras 与校验规则不得改。
