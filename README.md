# 中文社区汉化包

这是一个面向 Vintage Story 游戏本体与模组汉化的聚合语言包仓库。

[![Downloads](https://img.shields.io/github/downloads/vscn-studio/VintageStory-Chinese-Language-Package/total?style=flat-square&label=Downloads)](https://github.com/vscn-studio/VintageStory-Chinese-Language-Package/releases)
[![Release](https://img.shields.io/github/v/release/vscn-studio/VintageStory-Chinese-Language-Package?style=flat-square&label=Translation)](https://github.com/vscn-studio/VintageStory-Chinese-Language-Package/releases)
[![Contributors](https://img.shields.io/github/contributors/vscn-studio/VintageStory-Chinese-Language-Package?style=flat-square)](https://github.com/vscn-studio/VintageStory-Chinese-Language-Package/graphs/contributors)
[![Stars](https://img.shields.io/github/stars/vscn-studio/VintageStory-Chinese-Language-Package?style=flat-square)](https://github.com/vscn-studio/VintageStory-Chinese-Language-Package/stargazers)
![Language](https://img.shields.io/badge/Language-Simplified%20Chinese-blue?style=flat-square)
[![License](https://img.shields.io/github/license/vscn-studio/VintageStory-Chinese-Language-Package?style=flat-square)](LICENSE)
![Game](https://img.shields.io/badge/Game-Vintage%20Story-6b8e23?style=flat-square)
![Localization](https://img.shields.io/badge/Type-Localization-orange?style=flat-square)
![Community](https://img.shields.io/badge/Maintained%20by-VSCN%20Studio-8b5a2b?style=flat-square)

## 相关页面

| 名称 | 地址 |
| --- | --- |
| VSCN-Studio 网站 | <https://vscn.studio> |
| 译名标准化页面 | <https://vscn-studio.github.io/VintageStory-Chinese-Language-Package/docs/terminology/> |
| 游戏模组库 | <https://mods.vintagestory.at/vscnlangpack> |
| GitHub Releases | <https://github.com/vscn-studio/VintageStory-Chinese-Language-Package/releases> |

## 安装到 Vintage Story

1. 从官方模组库或 GitHub Releases 下载汉化包 ZIP。
2. 将下载的 ZIP 放入 Vintage Story 的 `Mods` 目录。
3. 启动游戏后，语言包会以 `vscnlangpack` 这个模组 ID 被识别，并覆盖你已安装且受支持模组的对应简体中文语言文件。
4. 客户端会从 GitHub Releases 补装缺少的配套模组，看到安装提示后重启游戏。

汉化包内置 [Crawl&Dive 0.2.5、Progressive Bleeding 1.7.1、Modular Beds 0.7.0、AstraTerra 0.16.1 和 Vintage Fireworks 0.26.3 的客户端适配](src/ModpackLocalizationBridge/README.md)，可翻译匍匐与飞扑警告、快捷键名称、出血模组的设置界面、随材质和寝具变化的床名与提示、天文仪器读数、星图和观测日志，以及烟花发色材料提示、口径和烟花秀消息。无需另装独立适配补丁或修改服务器。

## 自动更新模组

客户端上的中文社区汉化包（`vscnlangpack`）会从本仓库的 GitHub Releases 补装或更新中文社区汉化包更新器（`vscnlangpackupdater`）。更新器也会从同一发布页补装或更新汉化包。两者都会检查最新正式版，并根据模组 ID 和版本识别已有安装，支持改过文件名的 ZIP 和自定义模组目录。

缺失的模组安装到玩家的 `Mods`。已有模组在原目录下载安装，文件校验成功后清理同 ID 的旧包，再提示重启游戏。旧的解包目录会移入模组搜索目录旁的 `VscnModBackups`，保留玩家放入的额外文件。只有旧版纯内容汉化包的玩家，首次需要安装一次新版汉化包或新版更新器。

默认通过九个 GitHub 加速地址依次尝试更新，最后回退到 GitHub 直连。可在 `ModConfig/vscnlangpackupdater.json` 的 `githubUrlTemplates` 中调整顺序。完整配置见[更新器说明](src/Updater/README.md)。

### 独立服务器

要让新版在**本次开服直接生效**，从 GitHub Releases 下载 `VscnServerStartup.dll`，放在 `VintagestoryServer.dll` 旁，并在开服脚本中为服务器进程设置 `DOTNET_STARTUP_HOOKS`。服务器会先检查、校验和安装汉化包与更新器，再扫描模组。已有的两个 ZIP 可继续放在原目录。配置示例见[开服前更新](src/Updater/README.md#开服前更新)。

在 `Logs/server-main.log` 中搜索 `[VSCN] 本次启动已加载` 可核对实际版本。只安装 ZIP 时，服务器在开服后后台检查，新包在下次启动时生效。将服务器数据目录 `ModConfig/vscnlangpackupdater.json` 中的 `enabled` 设为 `false` 可关闭更新。

客户端和服务器各自管理本地安装。玩家可以带着汉化包加入未安装它的服务器，也可以用原版客户端加入已安装汉化包的服务器。玩家界面的汉化由本地客户端提供。

## 参与贡献

提交模组或游戏本体翻译、维护术语表、构建和发布汉化包的步骤见[贡献指南](CONTRIBUTING.md)。
