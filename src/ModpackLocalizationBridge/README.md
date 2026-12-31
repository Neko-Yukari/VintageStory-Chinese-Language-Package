中文社区汉化包内置 Crawl&Dive 0.2.5 和 Progressive Bleeding 1.7.1 的客户端本地化适配。仅为 `catalog.json` 中审核过的界面文本调用 `Lang.GetUnformatted`，译文保存在各模组的 `zh-cn.json`。其他版本跳过适配。

不替换原模组程序集。配置键、生物族代码、网络动作、数值格式和武器内部标识不进入替换表。武器显示名称在界面文本拼接完成后翻译；动态伤害预览按文字片段翻译；服务器返回的状态在客户端读取后翻译。非简体中文环境返回原文。缺失语言条目时保留原文。

默认打包时，`LanguagePackBootstrap` 将适配代码和映射表编入 `vscnlangpackbootstrap.dll`，使用游戏自带的 Harmony。两款模组可独立启用。若整合包已启用独立适配模组 `hansjackmodpacklocalization`，内置适配会跳过这两款模组，避免重复应用补丁。

旧整合包仍可通过 `dotnet build src/ModpackLocalizationBridge -c Release -p:VintageStoryDir=<游戏目录>` 单独构建适配程序集。

程序集集成检查需要当前安装版本的两个模组 DLL，可从原模组 ZIP 解压到本地 `build` 目录后运行：

```powershell
dotnet run --project tests/ModpackLocalizationBridge.Checks -c Release -p:VintageStoryDir="<游戏目录>" -- "<游戏目录>" "<仓库目录>" "<CrawlandDive.dll 路径>" "<ProgressiveBleeding.dll 路径>"
```

检查使用默认汉化包的客户端程序集，直接读取 `projects/assets/crawlanddive` 和 `projects/assets/progressivebleeding` 的译文，验证爬行警告、配置界面和服务器状态等文本。游戏及原模组 DLL 不纳入 Git。

## Modular Beds 0.7.0

默认汉化包的 [ModularBedsLocalization](../LanguagePackBootstrap/ModularBedsLocalization.cs) 仅在简体中文客户端翻译模组拼接的床名、组装提示、材质和床褥加成。木材、金属、鞍毯和毛皮沿用本体译名，枕头和床垫等沿用模组语言文件。适配只处理显示文本，不改动物品属性或存档。其他模组版本跳过适配。

可用原模组和前置库 Attribute Rendering Library 的 DLL 检查床名、组装提示、寝具组合及英文回退。

```powershell
dotnet run --project tests/ModpackLocalizationBridge.Checks -c Release -p:VintageStoryDir="<游戏目录>" -- "<游戏目录>" "<仓库目录>" --modularbeds "<ModularBeds.dll 路径>" "<AttributeRenderingLibrary.dll 路径>"
```

## AstraTerra 0.16.1

物品、方块、快捷键和九篇手册使用模组的语言键。[AstraTerraLocalization](../LanguagePackBootstrap/AstraTerraLocalization.cs) 从 [runtime-zh-cn.json](../../projects/assets/astraterra/0.16.1/astraterra/runtime-zh-cn.json) 读取仪器界面、星表名称、图册和命令回执的译文。客户端在只读窗口分页前翻译日志副本，存档与命令参数保留原值。

原模组的星座、游星命名窗口调用返回布尔值的 SetValue 接口。游戏 1.22.8 的对应接口返回 void，适配会跳过这两个窗口。在 1.23.0-pre.5 上可同时检查两个窗口的适配。

```powershell
dotnet run --project tests/ModpackLocalizationBridge.Checks -c Release -p:VintageStoryDir="<游戏目录>" -- "<游戏目录>" "<仓库目录>" --astraterra "<AstraTerra.dll 路径>"
```

## Vintage Fireworks 0.26.3

物品、方块、烟花工作台、节目编辑器和三篇手册使用模组语言键。创造栏分类使用游戏域的 `game:tabname-vintagefireworks`。[VintageFireworksLocalization](../LanguagePackBootstrap/VintageFireworksLocalization.cs) 在客户端翻译发色材料、口径、时间单位和命令帮助，并将服务器发来的英文或德文烟花秀消息按原语言键显示为中文。

原模组的节目编辑器调用游戏 1.22 中返回 void 的 SetValue 接口。在 1.23.0-pre.5 上，该接口返回布尔值，适配会跳过编辑器 UpdateTexts 方法中的秒数单位。可用游戏 1.22.8 和原模组 DLL 运行检查。

```powershell
dotnet run --project tests/ModpackLocalizationBridge.Checks -c Release -p:VintageStoryDir="<游戏目录>" -- "<游戏目录>" "<仓库目录>" --vintagefireworks "<vintagefireworks.dll 路径>"
```
