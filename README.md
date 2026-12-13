# OpenBlock

OpenBlock 用 C#、.NET 10、Silk.NET、SDL 和 Vulkan 构建。窗口固定为 1280 × 720。新世界默认从飞行视角开始，玩家周围保留 5 × 5 个可见区块。

## 第一次建造

按 E 打开制作面板，按 2 选择 Slate，按 Enter 将 2 块石头加工为 2 块板岩。按 E 返回，已自动选中板岩。用准星指向六格内的地面，看到金色轮廓后按右键铺设。按住左键可以回收。

| 成品 | 每批材料 | 产量 | 快捷键 |
| --- | --- | --- | --- |
| Boards 木板 | 原木 1 | 3 | 9 |
| Slate 板岩 | 石头 2 | 2 | 0 |
| Adobe 土砖 | 泥土 3、沙 1 | 4 | - |
| Mosaic 镶嵌砖 | 板岩 2、树叶 2、水 1 | 4 | = |

面板中用方向键、滚轮、单击或 1–4 选择配方。右侧 Have / Need 显示持有量和需求量，橙色表示不足。左侧 READY 显示最多可做的批数，右侧 Make all 显示总产量。点击 Make 或 Make all 可以直接制作。Enter 做一批，Shift + Enter 做最多的完整批次。E 或 Esc 返回。面板打开时暂停移动与方块操作。

## 界面与材质

F1 隐藏或恢复准星、目标轮廓和快捷栏。隐藏后仍可按 E 打开制作面板。快捷栏下沿显示库存比例，抬高的薄荷色格子表示当前选择。

世界和物品图标共用 Graphics/Shaders/material.glsl 中的原创程序化纹理。每面使用 32 × 32 格采样，近处显示纹理，远处减弱细节。方块角落根据周边遮挡计算明暗。

## 操作

- WASD 移动，鼠标转向，左 Shift 加速。F 切换飞行和步行。飞行时空格上升，Ctrl 下降。步行时空格跳跃，在水中按住上浮。
- 左键采集，右键放置，按住连用。中键选择准星指向的方块类型，滚轮切换 12 格。Esc 释放鼠标，单击重新捕获。
- 数字 1–8 对应草、泥土、石头、水、沙、原木、树叶、雪。初始库存依次为 32、32、16、4，其余为零。每格上限 64，满格后无法继续采集该材料。基岩不可破坏。
- 地形包括平原、森林、沙漠、岸边、山地和洞穴。世界使用独立的程序化色彩、表面纹理和几何图案。
- 区块使用各自的 Vulkan 顶点缓冲。方块变更时只刷新所属区块和受到面或角落遮蔽影响的相邻区块。

## 存档

F5 保存。发生改动后每累计 30 秒自动保存一次，正常关闭也会保存。存档记录方块变化、库存、选择、位置、朝向和飞行状态。覆盖时上一份文件保留为 .json.bak。恢复时先关闭程序，将当前文件另存，再复制备份并去掉 .bak。

源码运行使用 bin/Debug/net10.0/cseed 或 bin/Release/net10.0/cseed，独立解压运行使用 exe 旁的 cseed。存档文件为 world-<种子>.json。更换目录时可复制原 cseed 文件夹。v4 读取 v1–v3，保留原地形生成器。v3 的八格库存追加四个空格，早期无库存的存档使用初始物资。旧程序无法读回 v4。

Windows x64 包已包含运行时。请完整解压并保留 Graphics/Shaders 目录，需要支持 Vulkan 的显卡驱动。

## Run

Install the .NET 10 SDK and a Vulkan-capable graphics driver. From this directory, run:

```powershell
dotnet run
```

Build and run the optimized Release configuration with:

```powershell
dotnet build OpenBlock.csproj -c Release
dotnet run --project OpenBlock.csproj -c Release
```

To create a self-contained Windows x64 release folder with .NET and package dependencies bundled into one executable, run:

```powershell
dotnet publish OpenBlock.csproj -p:PublishProfile=Windows-x64
```

The published app is placed in `bin/Release/net10.0/publish/win-x64`. Keep the `Graphics/Shaders` folder beside `OpenBlock.exe`.

The window closes when you close it. Choose a seed with:

```powershell
dotnet run -- --seed 12345
```

Print the top-down console map instead of opening the window:

```powershell
dotnet run -- --map --seed 12345
```

## 修改着色器

工程已附带编译好的 SPIR-V。若编辑 GLSL，可在安装了 glslc 的 PowerShell 中从项目根目录执行以下命令，再重新发布。修改共享材质时需要同时更新两个片段着色器。

```powershell
Push-Location Graphics/Shaders
try {
    foreach ($shader in 'voxel.vert', 'voxel.frag', 'crosshair.vert', 'overlay.frag') {
        glslc -I. $shader -o "$shader.spv"
        if ($LASTEXITCODE -ne 0) { throw "Shader build failed $shader" }
    }
} finally {
    Pop-Location
}
```
