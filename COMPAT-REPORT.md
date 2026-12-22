# work-compat：脚本写法容错与缺失分发分支

只读扫描 + 引擎改动。游戏目录 `D:\test\装甲` 未被写入。

## 修复前后对比（同一套扫描器，`scan/scan.py`）

| 指标 | 修复前 | 修复后 |
|---|---:|---:|
| 内建调用总数 | 57391 | 58538 |
| 会抛异常的调用点（按 `文件:行` 去重） | **108** | **1** |
| 其中 `#` 颜色位数错误 | 1 | 1 |
| 其中 `SetTone` 未知色调 | 45 | 0 |
| 其中 `SetShade` 未知档位 | 30 | 0 |
| 其中 `Zoom` 的 `@delta` | 27 | 0 |
| 其中 `Move`/`Fade` 参数错位/拼写 | 4 | 0 |
| 其中 `SetFont` 描边/颜色 | 2 | 0 |
| 分发器无 case 的未知函数 | 13 个 / 1536 次 | 0 / 0 |
| 未知函数（含脚本笔误） | 24 | 16 |
| 未知常量 | 2877 | 2869 |

剩下的唯一崩溃点是 `sys_config.nss:50` 的 `SetFont("黑体",21,#00000,...)`，属 work-ui 负责的 5 位颜色问题，未在本分支改动。

## 改了哪些文件

引擎（`engine/nitrosharp/src/`）：

- `NitroSharp.NsScript/NsxArgumentException.cs`（新增）：可恢复的参数转换异常。
- `NitroSharp.NsScript/VM/NsScriptVM.cs`：`dispatchBuiltIn` 捕获 `NsxArgumentException`，记录一条带函数名/脚本/行号的告警（同位置去重），把该调用的返回值置为 `Null`，然后照常 `Pop(argCount)` + `Push(Null)`，线程继续执行下一条指令。其他异常仍走 `ReportException` 并重新抛出。
- `NitroSharp.NsScript/VM/BuiltInFunctionDispatcher.cs`：`SetTone`/`SetShade` 语义化、`Zoom` 保留 `@delta`、`Move`/`Fade` 的 ease/wait 容错、`SetBlur`/`SetFrequency`/`SetPan`/`SetStream`/`SetFov`/`LoadFont`/`ClearScore`/`Escape` 新增分支；`ArgConsumer` 增加 `PeekType`/`Remaining`/`SkipRemaining`/`TakeOptConstant`/`TakeOptEaseFunction`/`TakeScaleRational`/`TakeEaseAndWait`，并把 `UnexpectedType` 改为抛 `NsxArgumentException`。
- `NitroSharp.NsScript/VM/BuiltInFunctions.cs`：新增 `SetTone(query, NsTone?)`、`Blur`、`SetFrequency`、`SetPan`、`SetStream`、`LoadFont`、`ClearScore`、`Escape` 虚方法；`SetFieldOfView` 改为 `(EntityQuery, float)`。
- `NitroSharp.NsScript/BuiltInConstant.cs`：新增 `Sepia`/`NegaPosi`/`KitanoBlue`/`ExtraLight`/`Light`/`SemiHeavy`/`ExtraHeavy`/`Nomore`。
- `NitroSharp.NsScript/Primitives/Enums.cs`：新增 `NsTone`。
- `NitroSharp.NsScript/Primitives/EnumConversions.cs`：`ToBlurPasses`、`ToTone`。
- `NitroSharp.NsScript/Primitives/NsRational.cs`：新增 `IsDelta`。
- `NitroSharp.NsScript/Primitives/NsColor.cs`：新增 `IsUnspecified`/`Unspecified`/`TryFromString`/`TryFromConstant`。
- `NitroSharp.NsScript/Primitives/NsCoordinate.cs`、`NsTextDimension.cs`、`NsFontWeight.cs`：转换失败改抛 `NsxArgumentException`，`NsFontWeight` 接受 `null`。
- `NitroSharp.NsScript/Syntax/Markup/MarkupParser.cs`：未知标签不再抛 `NotImplementedException`，保留内部文字并记录标签名；结束标签大小写不敏感；`<FONT size>` 解析失败不抛。
- `NitroSharp.NsScript/Syntax/Markup/Nodes.cs`：`MarkupContent.Parse(text, out unsupportedTags)`。
- `NitroSharp.Rebuild/Builtins.cs`：`SetTone`/`Blur`/`LoadFont`/`ClearScore`/`Escape` override；`SetFont` 支持 null 颜色/描边；`Zoom` 支持相对缩放；缺图占位从 `CornflowerBlue` 改为**全透明** `RgbaFloat.Clear`。
- `NitroSharp.Rebuild/Text/Dialogue.cs`、`Graphics/RenderItems/TextBlock.cs`：未知标签告警一次。

测试：`NitroSharp.NsScript.Tests/ScriptToleranceTests.cs`（新增 9 个用例，全部自造小脚本）。

## 各类语义的具体做法

**SetTone**：`Monochrome` 仍走 `Grayscale`；`Sepia`/`NegaPosi`/`KitanoBlue` 分发到新虚方法 `SetTone(query, NsTone?)`；`null` 表示取消（传 `null`）。Rebuild 侧目前只对 `Monochrome` 有渲染，其余打一条告警占位，等界面子代理合并后接。

**SetShade**：七档全部映射为 `BoxBlur` 次数：

| 档位 | 次数 | 依据 |
|---|---:|---|
| `EXTRALIGHT` | 2 | **近似** |
| `LIGHT` | 4 | **近似** |
| `MEDIUM` | 8 | 原实现 |
| `SEMIHEAVY` | 12 | **近似** |
| `HEAVY` | 16 | 原实现 |
| `EXTRAHEAVY` | 24 | **近似** |
| `NOMORE` | 0 | 关掉模糊（脚本里紧跟 `CreateStencil` 之后，语义明确） |

原引擎只定义了 `Heavy`/`Medium` 两档，其余四档的次数是按脚本里“由轻到重”的命名顺序插值出来的，没有官方依据，属**近似**。

**Zoom 的 `@delta`**：核对后发现 `NsNumeric` 已能表达 delta，但 `Zoom` 用的是 `NsRational`（没有 delta 标志）。改动最小的做法是给 `NsRational` 加一个 `IsDelta`（默认 false，`Rebase` 透传），新增 `TakeScaleRational()` 保留 `@` 标志，`Builtins.Zoom` 里对 delta 加上实体当前 `Transform.Scale`。千分比单位（分母 1000）不变。

**Move/Fade 参数错位**：新增 `TakeEaseAndWait`，规则是「最后一个 boolean/number/null 操作数是 wait，剩下的操作数里最后一个 ease 常量是 ease」。因此：
- `Fade("$ナ名PM1000",0,0,false)` → wait=false，ease=Linear；
- `Move("SaveNEW",0,0,-100,false)` → 同上；
- `Move("@StL*", 300, @0, @60, null, Axl1)` → ease=Axl1，wait=0（原来把 `Axl1` 当 wait 会抛）；
- `Move("...", 300, -922, -296, Dxl1, faslse)` → ease=Dxl1，`faslse` 既不是 ease 也不是 wait，忽略。

**大小写不同的 NULL/TRUE/FALSE**：先查了脚本用法。`NULL` 473 次全部出现在 `SetVolume(..., NULL)` / `SetFrequency` / `SetPan` 的 ease/尾参位置，语义就是 `null`；`TRUE`/`FALSE` 各 91 次全部是 `$DebugPatarn=TRUE;` 这类赋值，语义就是布尔。词法器的 `RecognizeKeyword` 已经支持 `null`/`Null`/`NULL`、`true`/`True`/`TRUE`、`false`/`False`/`FALSE`，所以**不需要额外别名**，它们本来就是关键字。之前扫描器报「未知常量」是扫描器的判定口径问题，已修正。`NO` 保持字符串（它是 `Array(#ConfigCV_Name, NO, ...)` 的占位符，脚本里靠 `$ConfigCV_Max=Count(...)` 和 `=="NO"` 比较）。

**拼写错误 `ture`/`nulll`/`faslse`**：不加别名，走通用容错跳过。

**未知对话标签**：`<VALUE name=$...>` 现在被忽略但保留内部文字，并打一条 `Unknown dialogue markup tag '<VALUE>' ignored; its text is kept.`（每个标签名一次）。结束标签比较改为 `OrdinalIgnoreCase`，`</Font>` 能正确闭合 `<FONT>`。

**SetFont 的 null 描边**：`function_select.nss:265` 的 `SetFont("@黑体", 20, #000000, #FFFFFF, 500, NULL)` 里 `NULL` 是第 6 个参数（描边位置），现在 `TakeOutlineOffset` 接受 `Null`/`Numeric`/`String` 并返回 `Unspecified`，即无描边。

## 新加的分发分支与参数含义

依据脚本实际用法反推（每类都贴了代表性调用）：

| 函数 | 参数含义 | 实现状态 |
|---|---|---|
| `SetBlur` | 3 种形态：`(e,false)` / `(e,passes,enable,duration,feather)` / `(e,enable,passes,duration,feather,wait)`，按类型分派 | 转 `BoxBlur(query, passes)`，duration/wait 未建模 |
| `SetFrequency` | `(e, duration, value, ease)`，value 为千分比播放速率 | 只分发 + 虚方法，留给音频端 override |
| `SetPan` | `(e, duration, value, ease)`，千分比声像 | 同上 |
| `SetStream` | `(e, milliseconds)`，音频定位 | 同上 |
| `SetFov` | `(cube, degrees)`，只被 `function_cockpit` 用到 | 只分发 + 虚方法 |
| `LoadFont` | `(e, family, size, color, outline, weight, outlineOffset, glyphs)` | Rebuild 里空实现（字形按需光栅化） |
| `ClearScore` | `(Local\|Global)` | 分发 + 虚方法，Rebuild 打告警 |
| `Escape` | `(target)` | 分发 + 虚方法，Rebuild 打告警 |

`SetBlur` 的 5 参形态（`SetBlur("絵ブラー１", 8, true, 400, 200)`）说明第 2 参是 passes 而不是 enable，6 参形态则相反；两种都按类型识别。

## 不实现的函数（查证结果）

| 名字 | 出现次数 | 查证结论 |
|---|---:|---|
| `WaitFade` | 4 | 引擎（含 legacy/wip 参考实现）从未定义过，`BuiltInFunction` 枚举里也没有。调用形如 `WaitFade("エフェクト*", null)`，紧跟在 `Fade(...)` 之后，属于脚本作者的辅助函数，但**该函数在任何 `.nss` 里都没有 `function` 声明** —— 是笔误或未启用的残留。 |
| `WaitZoom` | 3 | 同上，`WaitZoom("絵効果サフ", null)` 跟在 `Zoom(...)` 之后，无定义。 |
| `Waitkey` | 2 | `Waitkey(500)`，正确拼写是 `WaitKey`（大小写不同）。NS 标识符大小写敏感，所以它是未定义标识符。属笔误。 |
| `MoveCamera` | 125 | `function_cockpit.nss` 大量使用，但引擎与脚本都无定义，且 legacy/wip 都没有。属未实现的 3D 驾驶舱功能，不是笔误。 |
| `CreateCamera` | 40 | 同上，与 `MoveCamera` 配套。 |

以上五个按任务要求**只记录不实现**。`SetVertex`(382)、`SetScrollSpeed`(7) 属 work-ui 分工，`SetText`/`TypeBegin`/`SL_Rightdown*`/`DeleteFw`/`ShakeOne`/`MoveFFPstop`/`CreateTextureadd`/`CreateColorSaddP` 各 1 次，均为脚本笔误或已废弃，走通用容错/静默跳过。

## 缺图占位

- 静态字面量里 3510 个「找不到」的名字，**2902 个只是缺挂载点前缀**（`cg/fw/x.png` 对应归档内 `fw/x.png`），实际存在。
- 真正缺失 608 个，其中 334 个的**文件名在归档别处存在**（动态拼接的中间产物，如 `-000.png`、`bg001_空a_02.jpg` 这类被拼在别的路径下的片段）。
- 官方界面（`cg/sys/`）真正缺失 **157 个**，分布：

| 子目录 | 缺失数 | 影响 |
|---|---:|---|
| `tv/` | 88 | 电视噪点动画，`function_stand.nss` 用 |
| `save/` | 50 | 存读档的 `page_off/on/over`、`セーブアニメ連番/ロードアニメ連番` 帧序列、`nodataベース`、`txt_totaltime` |
| `title/` | 13 | `hit.png`、`コピーライト.png`、`ライナー画像-000.png` 等（注意：`prutestselect.nss` 里的 `back02/exit01/load01` 也是这一批） |
| `adv/` | 3 | `kw_00/03/04.png` |
| `extra/`、`icon/`、`magiccube/` | 各 1 | |

这些缺失会让对应控件**完全没有图形**（不是色块），因为引擎原来用 `CornflowerBlue` 的 50×50 方块占位，现在改为**全透明**。理由：官方界面的控件位置由脚本坐标决定，透明占位不会遮住底下的官方背景图；而蓝色方块会直接糊在界面上，破坏「必须是官方界面」的要求。每次缺图仍打一条 `Failed to resolve texture '...' as image entity or VFS asset.` 告警（同路径一次）。

## 测试命令与真实结果

```
# WSL2，~/n2-work/work-compat
bash /mnt/d/tmp/n2-muramasa/n2lock.sh timeout 900 \
  dotnet build engine/nitrosharp/src/NitroSharp.Rebuild/NitroSharp.Rebuild.csproj -m:2
→ Build succeeded.

bash /mnt/d/tmp/n2-muramasa/n2lock.sh timeout 900 \
  dotnet test engine/nitrosharp/src/NitroSharp.NsScript.Tests/NitroSharp.NsScript.Tests.csproj -m:2
→ Failed: 1, Passed: 5892, Total: 5893
  唯一失败是基线已有的 LexerTests.ValidIdentifier("bg165_03_3_O-FRONT見上げ_a")，
  已用 baseline 副本复现：基线 5883 通过 / 1 失败，同一用例。

bash /mnt/d/tmp/n2-muramasa/n2lock.sh timeout 1800 python3 tools/nitrosharp/test-upstream.py
→ NitroSharp.Tests 81 tests; failures: [EntityQueryTests.InvalidQueriesDoNotParse("foo/")]
  NitroSharp.NsScript.Tests 5893 tests; failures: [LexerTests.ValidIdentifier("...O-FRONT見上げ_a")]
  即两个已知失败，无新增。

python3 tools/nitrosharp/test-profiles.py
→ Ran 11 tests, OK
```

新增 9 个回归用例全部通过：`UnknownToneNamesReachTheHostInsteadOfThrowing`、`EveryShadeGradeMapsToABlurPassCount`、`ZoomAcceptsRelativeScaleOperands`、`FadeWithBooleanInTheEaseSlotTreatsItAsWaitFlag`、`MoveWithFourOperandsKeepsCoordinates`、`BadArgumentSkipsTheCallAndExecutionContinues`、`EngineFailuresStillPropagate`、`UnknownMarkupTagKeepsItsText`、`ClosingTagIsCaseInsensitive`。

## 没做 / 只是近似的部分

- `SetShade` 的 `EXTRALIGHT`/`LIGHT`/`SEMIHEAVY`/`EXTRAHEAVY` 四档模糊次数是**近似值**，没有官方依据。
- `SetTone` 的 `Sepia`/`NegaPosi`/`KitanoBlue` 只做了分发和虚方法，**渲染未实现**（Rebuild 侧只打一条告警），等 work-ui 合并后接。
- `SetBlur` 的 duration 与 wait 语义未建模，目前只把 passes 转给 `BoxBlur`；feather 参数被消费但忽略。
- `SetFrequency`/`SetPan`/`SetStream`/`SetFov` 只有分发和虚方法，**无实现**（音频端 override 留给 work-audio）。
- `LoadFont` 是空实现（字形按需光栅化，预载列表被忽略）。
- 未在真机/MuMu 上验证，只做了编译 + 单测；`SetShade`/`SetTone` 的实际画面效果未看。
- `WaitFade`/`WaitZoom`/`Waitkey`/`MoveCamera`/`CreateCamera` 按要求只记录不实现。

## 合并时要注意的共享文件

以下文件同时被其他分支改动，冲突可能性高，我这边都保持了最小改动：

| 文件 | 我改了什么 | 冲突风险 |
|---|---|---|
| `VM/BuiltInFunctionDispatcher.cs` | `SetTone`/`SetShade`/`Zoom`/`Move`/`Fade`/`SetFont` 的参数读取 + 新增 8 个 case + `ArgConsumer` 新方法 | 高：work-ui 会改 `SetVertex`/`SetScrollSpeed`/`DrawTransition`，work-audio 会改 `SetVolume`/`LoadAudio` |
| `VM/BuiltInFunctions.cs` | 新增 8 个虚方法，`SetFieldOfView` 签名变更 | 中：work-audio 会加音频虚方法 |
| `Rebuild/Builtins.cs` | `SetTone`/`Blur`/`LoadFont`/`ClearScore`/`Escape`/`SetFont`/`Zoom`/缺图占位 | 高：work-ui 会改渲染相关，work-audio 会加音频实现 |
| `NsScriptVM.cs` | `dispatchBuiltIn` 的 try/catch + `ReportArgumentError` | 低 |
| `BuiltInConstant.cs` / `Primitives/Enums.cs` | 新增枚举成员（追加在末尾，不改变已有值） | 低：都是追加，不影响序列化 |
| `Primitives/NsRational.cs` | 加 `IsDelta`（默认 false 的构造参数） | 低：兼容原三参调用 |
| `Primitives/NsColor.cs` | 加 `Unspecified`/`Try*` | 中：work-ui 的 5 位颜色修复可能也改这里 |
| `Syntax/Markup/*` | 未知标签不再抛、结束标签大小写不敏感 | 低 |

`NsxArgumentException` 是新文件，放在 `NitroSharp.NsScript` 根命名空间；如果其他分支也要加可恢复异常，直接复用这个类型即可。
