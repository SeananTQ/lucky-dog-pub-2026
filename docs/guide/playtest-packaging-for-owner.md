---
last_editor: Codex
last_edit: 2026-12-07
status: revised
---

# Playtest 打包指南（主人版）

## 这份指南解决什么

这份指南用于主人在当前电脑上生成可以发给外部测试者的 Windows Playtest ZIP。通过 SteamPipe 上传时，继续参阅 [Steam Playtest 上传指南（主人版）](steam-playtest-upload-for-owner.md)。

主人不需要在 Godot 导出窗口中手动填写加密密钥，也不需要每次打包都重新编译 Godot。脚本会自动完成导出、加密、混淆、检查和压缩。

## 当前已经准备好的东西

当前电脑已经具备完整打包环境：

- Godot 4.6.3 源码已经下载。
- Windows x86_64 .NET 自定义打包模板已经编译。
- PCK 加密密钥和存档签名密钥已经生成。
- Godot Mono 编辑器路径已经配置。
- C# 混淆工具已经固定版本。

因此，主人现在**不需要**再下载 Godot 源码，也**不需要**重新编译打包模板。

这些本机文件都放在 `.local-build/` 中，并且不会提交到 Git：

- `.local-build/godot-4.6.3/`：Godot 源码。
- `.local-build/templates/windows_release_x86_64.exe`：自定义 Windows 模板。
- `.local-build/secrets.psd1`：两把密钥，必须保密和备份。

## 平时怎样打 Playtest 包

在资源管理器打开：

```text
G:\Workspace\godot-project\lucky-dog-pub-2026
```

在该文件夹空白处打开 PowerShell，然后执行：

```powershell
.\lucky-dog-rise\Build\Build-WindowsPackage.ps1 -Channel Playtest
```

等待命令完成。看到以下提示表示成功：

```text
Package ready: ...LuckyDogRise-0.3.1-playtest-win-x64.zip
```

最终 ZIP 位于：

```text
G:\Workspace\godot-project\lucky-dog-pub-2026\GameBuild\
```

只需要把 `LuckyDogRise-<版本>-playtest-win-x64.zip` 发给测试者。

ZIP 解压后包含 `LuckyDogRise.exe` 和 `data_LuckyDogRise_windows_x86_64`。两者都属于完整游戏，测试者需要保持目录结构并运行 `LuckyDogRise.exe`，不能只单独复制 EXE。

不要发送以下内容：

- `.local-build` 文件夹。
- `secrets.psd1`。
- `staging` 文件夹。
- Godot 源码。
- 混淆映射文件。

## 打包脚本做了什么

主人执行一条命令后，脚本会自动：

1. 读取版本号和 Git 短提交号。
2. 使用 Playtest 渠道标记导出 Release 编译。
3. 使用自定义 Godot 模板生成加密 PCK。
4. 混淆游戏 C# 程序集。
5. 删除 PDB、console wrapper 和不应发布的文件。
6. 检查 Debug 入口和敏感文件是否残留。
7. 隐藏启动游戏十秒，检查 PCK、.NET、音频资源和 SFX cue。
8. 所有检查通过后生成 ZIP。

Playtest 包允许使用到香港时间 2027-01-07 结束。从 2027-01-08 00:00 起，游戏会提示测试包已过期并退出。2026-12-07 主人确认延长期限并保留到期保护，避免忘记关闭 Playtest 后长期开放。该限制也用于降低旧测试包继续转发的风险，但修改 Windows 系统时间仍可能绕过，因此不属于强 DRM。

某一步失败时不会生成新的合格 ZIP。主人应保留 PowerShell 中的错误文字，并交给后续开发人员处理，不要为了出包手动关闭加密或混淆。

## dirty 是什么意思

设置页可能显示：

```text
0.3.1 Playtest (1f39c51-dirty)
```

`dirty` 表示打包时工作区中存在尚未提交的修改。这对开发阶段的 Playtest 是允许的，方便快速测试。

但不同的 `dirty` 包可能显示相同 Git 提交号，因此重要外测前最好先提交一次代码，再重新打包。正式 Release 包完全不允许 dirty worktree。

## 是否还要自己编译 Godot 模板

当前电脑不需要，因为模板已经编译完成。

只有以下情况需要重新编译：

- 换了一台电脑。
- `.local-build` 被删除或丢失。
- Godot 从 4.6.3 升级到其它版本。
- PCK 加密密钥更换。
- 自定义模板损坏。

重新准备环境时，后续开发人员需要先确认 Python、SCons、Visual Studio C++、.NET 8、Git 和 Godot 4.6.3 Mono 编辑器可用。

如果是迁移到新电脑，应先从安全备份恢复原来的 `.local-build/secrets.psd1`，再执行：

```powershell
.\lucky-dog-rise\Build\Build-CustomTemplate.ps1
```

只有确认不再沿用任何旧 Playtest/Release 存档和模板，并且确实要建立全新密钥体系时，才执行：

```powershell
.\lucky-dog-rise\Build\Initialize-BuildSecrets.ps1
```

当前电脑已经有密钥，不要重复执行，也不要删除旧密钥后随意重建。

编译 Godot 模板可能耗时较长，但它不是日常打包步骤。模板和密钥没有变化时，可以反复使用同一个模板生成新 Playtest 包。

## 密钥必须怎样处理

主人需要将以下文件备份到仓库以外的安全位置：

```text
G:\Workspace\godot-project\lucky-dog-pub-2026\.local-build\secrets.psd1
```

不要打开后截图，不要发到聊天群，不要提交 Git，不要和测试包放在一起。

丢失密钥会带来两个问题：

- 无法继续使用旧的 PCK 加密模板体系。
- 新版本无法验证使用旧 HMAC 密钥签名的 Playtest 或 Release 存档。

## 正式 Release 怎样打

Release 不是当前日常测试命令。准备正式候选版本前，需要开发人员先完成：

1. 更新游戏版本号。
2. 完成 Playtest 人工验收。
3. 提交所有计划发布的改动。
4. 确认 `git status` 没有修改。

然后执行：

```powershell
.\lucky-dog-rise\Build\Build-WindowsPackage.ps1 -Channel Release
```

如果工作区不干净，脚本会拒绝 Release 构建。这是保护措施，不应绕过。

## 亲友测试诊断包

测试者遇到启动、Steam、LinkTree、盲盒或存档异常时，让他在设置页点击“导出诊断包”。游戏会优先把以下 ZIP 放到 Windows 当前登记的“下载”文件夹，并自动打开资源管理器选中它：

```text
LDR_Diagnostics_<Steam昵称或状态>_yyyyMMdd-HHmmss.zip
```

该路径会跟随 Windows 的下载文件夹设置；下载目录迁移到 D 盘或其他盘符时，不要求测试者去 C 盘寻找。如果系统下载目录不可用，游戏会回退到自身用户数据目录中的 `diagnostic-exports` 文件夹，并在界面上显示实际结果。

主人只需要让测试者把生成的 ZIP 原样发送回来，不需要让他手动查找存档、Godot 日志或 Steam 文件。诊断包包含近期结构化事件、Godot 日志和摘要，导出时会清理已知的本机用户名、计算机名和 SteamID。

公开 Playtest 继续保留手动导出入口，但不自动上传日志。由玩家主动点击、查看文件位置并决定是否发送，可以兼顾排障能力与隐私边界。

## 每次发包前主人检查什么

至少检查：

- 设置页显示正确版本和 `Playtest`。
- Debug 页入口不存在。
- 普通界面不显示 `CHIPS`、`LOCAL`、`STEAM`、`FALLBACK` 等内部诊断标签。
- 小狗钻出动画结束后，Counter 和真实桌宠正常出现。
- 桌宠大小五档均可应用；“保留”后重启仍生效，“恢复”和十秒超时不保存候选档位。
- 五档下的小狗、Counter、盲盒倒计时气球、Loading 图标和桌宠开盒表演比例一致且文字清晰。
- 3x、4x 下系统功能面板不会被宿主窗口裁切；4 宫和 6 宫的面板底部与小狗的任务栏吸附下沿对齐。
- 桌宠吸附任务栏时会跟随任务栏高度变化；未吸附时保持玩家放置的位置，Counter 不执行任务栏居中。
- 扑克模式不执行任务栏自动吸附。
- 分别验证 Steam 及时 Ready 和启动等待超时两条路径；两种情况下小狗都能钻出并进入游戏。
- 启动等待超时且 Steam 仍未恢复时，只出现一次非阻塞提示；恢复后自动同步，不要求玩家重启游戏。
- 可以切换桌宠和扑克模式。
- BGM、发牌、翻牌、筹码和敲桌音效正常。
- 主动和被动新手提示正常。
- 可以完成一局扑克。
- 存档重启后保持正常；设置页和其他公开页面中不存在“重置存档”入口。
- 盲盒提示、开盒和领奖流程正常。
- 设置页可以导出诊断 ZIP，并打开系统当前的下载目录。

正式发给外部测试者前，还需要至少在另一台 Windows 电脑测试一次。当前程序尚未进行 Windows 代码签名，另一台电脑出现 SmartScreen 提示属于已知情况。

## 当前还没完成什么

- v0.3.4 尚未加入启动等待超时后的单次玩家提示。
- 项目和导出版本号尚未升级为 v0.3.4，也尚未生成最终 v0.3.4 Playtest 候选包。
- 启动超时提示完成后，尚需执行一次完整启动、Steam、盲盒、LinkTree、存档和诊断导出回归。
- 尚未完成另一台 Windows 电脑验收。
- 尚未完成盲盒完整回归。
- 尚未验证主存档和 backup 同时被篡改的处理。
- 尚未生成并验收正式 Release 包。
- 尚未配置 Windows 代码签名。
- SteamPipe 上传脚本已经接入；尚未填写真实 Depot ID，也尚未完成第一次真实上传和分支验收。
- `Puppy's Nap Time.mp3` 是否作为正式 BGM 仍需确认授权和最终播放策略。
