# OpenBlock 模组开发手册

当前模组接口版本为 6，游戏兼容标识为 `0.8`，存档格式为 v10。三者独立。窗口只显示 OpenBlock。

## API 6

新增 Drill、Solar、Collector。调用 game.Probe(new ModPoint(x,y,z)) 返回 (Block,Depth)，从 y-1 向下读最多 32 格，到 y=1 为止，首个非空气方块会阻断扫描。无命中返回 (Air,0)。可用于自制设备面板。旧版 API 入口继续可用。

## API 5

使用 game.Survey(x,z) 获取指定整数坐标的原始地貌 Name 和生成高度 Height。结果不包含树、建筑和玩家改动。地形版本 1 返回 LEGACY。旧接口继续可用。新增 Reaper、RainGauge、Pulse 三种方块。

## API 4

清单中设置 `"apiVersion": 4`。兼容标识仍用 `0.8`。在加载时调用 `game.RegisterBlock("ink", "Ink Tile", 0x35567A)`，成功后使用返回的方块注册配方，失败时跳过相关配方。完整示例见 FieldNotes。显示名称请用不超过 12 个 ASCII 字符。通过 `ResolveBlock("field-notes:ink")` 解析已注册方块。自定义实心方块共用 128–239 号段，不要硬编码编号。模组暂时移除时存档仍保存材料名称和颜色。

用 `WorldHeight` 查询世界上界（不含），用 `Vitals` 读取生存状态，用 `HasSignal` 检查供电。外部 DLL 具备当前用户权限，只加载可信代码。联机禁用外部模组。

## 第一次编译

Windows 发行包中的 `ModKit/ref/OpenBlock.dll` 是编译期引用。请把它留在 ref 中，运行时由宿主提供实际接口。安装 .NET 10 SDK，关闭游戏，在 `OpenBlock.exe` 所在目录打开 PowerShell。

```powershell
dotnet build ModKit/Examples/FieldNotes/FieldNotes.csproj -c Release -p:InstallMod=true
.\OpenBlock.exe
```

如果使用完整源码，先在 `OpenBlock.csproj` 所在目录运行下面两行。`WithNotes` 同时安装两个常规模组和 Field Notes。省略它时只安装前两个。

```powershell
dotnet build ModExamples/Install.proj -c Release -p:WithNotes=true
dotnet run --project OpenBlock.csproj -c Release
```

游戏里按 `/` 打开命令面板，输入 `note find sand`，回车后按 Esc，再按 F9。F5 保存并重启，`/note` 仍能读到内容。`/note clear` 清除本种子下的笔记。只加载游戏自带功能时可加 `--no-mods`。

## 从模板创建新模组

1. 在同一个 Examples 或 ModExamples 目录内复制 FieldNotes，保留上级 `Directory.Build.props`。改目录名、项目文件名、命名空间与类名。
2. 编辑 `mod.json`，设置唯一 `id`、名称、版本和入口 `assembly`。入口默认为项目名加 `.dll`。同步调整代码中的 Name、按键和命令名。模组 ID 会参与定位存档数据，应保持稳定。
3. 为这个项目使用 `-p:InstallMod=true` 编译。默认将入口 DLL、deps.json 和清单放到游戏旁的 `Mods/<项目名>`。如需其他输出目录，在命令后追加 `-p:ModFolder=D:\Games\OpenBlock\Mods`。第三方依赖需一同复制，宿主 OpenBlock.dll 不放到 Mods。
4. 重启后使用 `/mods`、`/help note` 或终端日志确认结果。重新安装模板会复制源清单，手动修改启用状态时请同时修改源清单。自定义的 config.json 不会被安装目标覆盖。

## 接口

完整声明见 `IOpenBlockPlugin.cs`。使用公开的具体类，提供无参数构造函数。所有 API 调用都应在游戏主线程的回调里完成。耗时工作不要阻塞游戏循环。模组与游戏以同一用户权限执行，请仅安装可信代码。

| 接口 | 使用方式 |
| --- | --- |
| OnLoad | 在这里注册命令、配方、按键。注册失败要检查返回值，键冲突会抛出异常 |
| RegisterCommand | 指令名以字母开头，最多 18 个字符。回调接收不含命令名的参数数组，返回一行提示。面板显示前 76 个字符，建议使用英文 |
| RegisterKey、Notify | 可注册 F6–F12，每键只能绑定一次。通知显示约 1.6 秒 |
| Player、Target、Clock、WorldSeed | 读取眼睛位置、朝向、飞行状态、6 格内的目标和相邻格、世界日、当日分钟及种子。无目标时 Target 为空 |
| NearestDrop、SetWaypoint | 按距离查地面物品，可按材料筛选。SetWaypoint(null) 清除当前目的地 |
| GetBlock、SetBlock | 读写现有方块。写入会检查世界范围、基岩、玩家占位、育林箱条件和非空储物箱。请处理失败返回值 |
| Count、TryExchange | 检查背包及快捷栏总数。交易先模拟全部扣料和入袋，材料或空间不足时保持库存原样 |
| RegisterRecipe、RegisterPattern | 无序配方最多四种材料。形状配方按行传入九格，Air 表示空格，可整体平移，最多四种材料。产量为 1 到 64。当前使用游戏已有的 ModBlock |
| SetObjective | 设置右上角短任务和进度。每个插件类一条，同时显示前三条。传 null 隐藏 |
| OnUpdate、OnDayChanged | 每个未暂停的有效更新帧，以及世界日变化时触发。游戏内休息会影响世界日 |
| OnBlockChanged | 整批世界操作完成后依次通知变动。单轮回调连锁改方块超过 256 次会停用触发越界写入的插件 |
| OnCrafted | 成功后收到来源、配方 ID、成品、实际总产量和批数。批量制作通知一次 |
| OnUnload | 用于保存配置和收尾。停用时移除该类的按键、配方、命令及任务提示 |

### 按种子保存

`SetWorldData("key","value")` 随世界存档，传 null 删除。每个模组 ID 和种子组合最多 256 条记录，键最多 64 个字符，值最多 8192 个字符。返回 false 时要处理写入失败。读取使用 `GetWorldData("key","fallback")`。暂时禁用模组仍会保留原记录。通用设置使用 `GetConfig` 和 `SetConfig`，保存在对应模组目录的 config.json，同一模组的各个世界共享。

### 一个交换命令

把下面代码放在模板的 OnLoad 方法里。玩家输入 `/trade` 时交两块石头换一块板岩。背包放不下或材料不足时不会扣料。

```csharp
if (!game.RegisterCommand("trade", "TRADE TWO STONE FOR ONE SLATE", _ =>
    game.TryExchange([new(ModBlock.Stone, 2)], [new(ModBlock.Slate, 1)])
        ? "TRADE COMPLETE" : "CHECK MATERIALS AND SPACE"))
    throw new InvalidOperationException("Command /trade is in use.");
```

完整示例可查看 TrailGuild 中的委托交付、路标、寻物和两种配方，以及 HelloMod 的开关灯和累计计数。程序集拥有独立依赖加载上下文。一个插件类回调异常时会停用该类，同一 DLL 中的其他插件类可继续运行。注册项会清理，插件已完成的世界修改不会自动回滚。
