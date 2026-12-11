# Soundpad for OpenDeck

在 Windows x64 上，用两个旋钮浏览 Soundpad，再用旋钮或独立按键播放音效。旋钮反馈针对 OpenDeck 2.14.x 的 200 × 100 屏显布局，类别与音效名称使用 Windows 字体绘制，支持中文。

## 安装和配置

1. 启动 Soundpad 并加载音效列表。插件通过 Soundpad 自带的本地 Remote Control 接口通信，无需指定程序路径。
2. 在 OpenDeck 的「插件 → 从文件安装」中选择 `dist/Soundpad-OpenDeck-1.0.0-Windows-x64.streamDeckPlugin`。
3. 将 Soundpad 分类下的 **选择分类** 和 **选择音效** 分别拖到同一台设备的两个旋钮，两个动作共享该设备的浏览位置。
4. 需要一键播放的声音可绑定到独立按键。将 **播放指定音效** 拖到按键上，在属性页先选分类，再按 `#序号　标记名` 选音效。选定音效即保存。可在多个按键上绑定不同音效。

| 控件 | 旋转 | 按下 |
| --- | --- | --- |
| 选择分类 | 在 Soundpad 可见类别和子类别间循环，同步选中 Soundpad 窗口中的类别，并将音效旋钮定位到该类第 1 项 | 播放当前选中的音效 |
| 选择音效 | 在当前类别内循环，屏显序号、总数和音效标记名 | 播放屏上所选音效 |
| 播放指定音效 | — | 播放本按键绑定的音效，独立于旋钮当前类别 |

类别内序号从 **1** 起算。音效有标记时优先显示 Soundpad 的 `tag`，标记为空时使用艺术家、标题或文件名。播放在按下事件触发，松开不会重复播放。声音输出沿用 Soundpad 的当前播放设置。

按钮保存类别、分类内序号、音效名称和文件路径。播放前插件重新读取列表，文件在同类别内重新排序后仍按新位置播放，音效被移出该类别、文件路径变更或类别改名时，请重新绑定。空类别显示「暂无音效」。Soundpad 离线时屏显「连接失败」，启动 Soundpad 后面板会自动重连。若配置页打开时 Soundpad 离线，请重新打开该动作的属性页以加载列表。

## 从源码构建和验证

Windows x64、.NET Framework 4.7.2 或以上，带系统 C# 编译器。在本目录运行：

```powershell
.\build.ps1
```

脚本编译可执行文件、运行模拟动作测试、校验安装包并生成源码压缩包。可使用以下命令测试隔离命名管道，以及可执行文件与本地模拟 OpenDeck 宿主的 WebSocket 注册、属性页查询和退出。

```powershell
.\build.ps1 -TestPipe
# WebSocket 测试使用 PowerShell 7.3 或更高版本
pwsh -File .\tests\socket-smoke.ps1
```

协议参考：[Soundpad Remote Control](https://www.leppsoft.com/soundpad/en/help/manual/tutorial/rc/) · [Leppsoft 示例客户端](https://www.leppsoft.com/soundpad/files/rc/SoundpadRemoteControl.java) · [OpenDeck](https://github.com/nekename/OpenDeck)
