# OpenBlock 0.9.0-alpha.3 验证记录

.NET 10 Linux Release，Inventory 10163 项、Movement 76 项、Integration 49 项。覆盖后台生成期间的编辑隔离、拒绝过期快照、太阳能遮挡、满箱停止、钻机取块、冷却与收集、探测指令。协议 2 三客户端时钟与建造同步、50003 次重复编辑通过。Xvfb 和 Mesa 软件 Vulkan 下练习场加载 24 个数据配方，按 F3 查看地貌，从 X=-8 飞行至 X=42，区块和高度信息更新。未测试 Windows 真机及大型房间长时间负载。

# OpenBlock 0.9.0-alpha.2 验证记录

Linux .NET 10 Release 打包通过。Inventory 10155 项，Movement 76 项，Integration 47 项。验证收获、满箱保护、复种、雨停断电、脉冲、地貌查询、避障、标记不加载区块。服务端测试包括同一坐标 50003 次编辑及三客户端同步。Xvfb 软件 Vulkan 启动练习场并载入 21 条数据配方。Windows 运行和 F3 新面板交互未确认。

# OpenBlock 0.9.0-alpha.1 验证记录

在 Linux、.NET 10 SDK 上运行 eng/Distribution.proj。Inventory 通过 10147 项检查，其中包含 10000 次确定性随机操作。Movement 通过 76 个场景，Integration 通过 45 项模组检查。服务端自检使用三个 TCP 客户端检查距离、放置、晚加入同步、删除和位置更新。

在 Xvfb、GLFW 和 Mesa 软件 Vulkan 上启动练习场和联机客户端，连接独立进程后画面显示 SHARED BUILD 1/16 和服务端种子 391。未测试 Windows 真机、音效、实体显卡性能或公网联机。
