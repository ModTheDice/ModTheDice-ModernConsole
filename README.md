# Modern Terminal Console for DICEOMANCER

> Modern F9 / backtick developer terminal with Tab autocomplete, Ctrl+R history search, copyable output, CJK monospace font, and multi-language UI.

[![Release](https://github.com/nonfriedchips/ModTheDice-ModernConsole/actions/workflows/release.yml/badge.svg)](https://github.com/nonfriedchips/ModTheDice-ModernConsole/actions/workflows/release.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-amber.svg)](LICENSE)

## 安装方式 (Installation)

### 方式一：游戏内一键安装（推荐）
1. 确保已通过 [**ModTheDice**](https://github.com/nonfriedchips/ModTheDice) 安装模组加载器与 ModMenu。
2. 在游戏内打开 **模组工坊 (F8)** -> 点击右上角 **「+ GitHub安装」**。
3. 粘贴本仓库链接即可一键下载安装：
```text
https://github.com/nonfriedchips/ModTheDice-ModernConsole
```
或在控制台 (F9) 执行：
```text
install_mod nonfriedchips/ModTheDice-ModernConsole
```

### 方式二：手动安装
1. 前往 [Releases](https://github.com/nonfriedchips/ModTheDice-ModernConsole/releases) 下载最新的 ModernConsole-v*.zip。
2. 解压至 <DICEOMANCER>/Mods/ 目录，确保目录结构为 Mods/ModernConsole/mod_manifest.json。

## 从源码构建 (Build from Source)

```powershell
.\scripts\package.ps1 -GameDir "C:\Program Files (x86)\Steam\steamapps\common\DICEOMANCER"
```
