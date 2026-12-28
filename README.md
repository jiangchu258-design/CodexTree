# CodexTree · 会话树

在 Windows 桌面上，把 Codex 项目、会话和分支铺在同一张画布里。双击节点回到原生聊天，点击桌面奶蛙回到画布，缩放比例保持不变。

**[下载 Windows x64 版](https://github.com/jiangchu258-design/CodexTree/releases/latest)**　·　[操作手册](docs/guide.md)　·　[夜间主题](docs/night.png)

![会话画布里的项目、分支和待办图钉](docs/canvas.png)

> 截图均为模拟数据。CodexTree 是独立的 Windows 桌面辅助工具，与 Codex 窗口配合使用。它没有修改 Codex 安装包，也不需要额外的 API Key。

## 快速开始

1. 在 Windows x64 上打开并登录 Codex 桌面客户端。需要客户端附带的 `resources/codex.exe`、本机 Python 和 .NET Framework 4.8。
2. 在 [Releases](https://github.com/jiangchu258-design/CodexTree/releases/latest) 下载名称带有 `windows-x64` 的 ZIP，把**整个目录**解压到有写入权限的固定位置。
3. 双击 `CodexTree.exe` 即可试用。需要开始菜单快捷方式和登录自启动时，运行 `Install.cmd`。若收起了画布，单击置顶的奶蛙即可展开。

默认使用 Codex 配套运行时中的 Python。若未安装该运行时，可把用户环境变量 `CODEXTREE_PYTHON` 设置为本机 Python 3.10 或更高版本的 `python.exe` 完整路径，然后重新启动工具。仅使用 Python 标准库。

## 操作速查

| 操作 | 效果 |
| --- | --- |
| 滚轮缩放、右键拖动 | 移动画布，保留当前布局 |
| 双击主会话 | 收起画布，并尝试滚动到主会话最新消息 |
| 单击带「侧聊 N」的节点 | 查看侧聊列表。双击条目并排打开，尝试定位最近引用 |
| 右键会话 | 切换未读状态、设为待办、查看原始分叉点或管理会话 |
| 拖动项目、Shift 拖动会话 | 调整画布上的层级，保留真实 Fork 记录 |
| 右键奶蛙 | 调整大小和透明度，或退出工具 |

![侧聊列表的运行中标记和未读红点](docs/side-chats.png)

绿色表示运行中，右上角红点表示未读。橙色图钉标记本地待办。侧聊数量旁的红点独立显示。

## 哪些操作会改变 Codex？

- **仅在画布生效**　自定义连线、项目层级、位置、主题、折叠和待办。布局保存在程序目录的 `state.json`。
- **同步到 Codex**　更改已读状态、改名、移动真实归属、项目管理、归档及恢复。归档项目会逐条归档直接所属的会话，请在两次确认时核对清单。恢复布局不能撤销这些操作。
- **本地数据**　通过本机 stdio App Server 读取会话和提交操作。工具会只读访问本机项目元数据、侧聊关系、回执以及任务日志。不要分享个人的状态文件、备份和待办文件。

## 兼容性和限制

工具依赖 Windows 桌面包、`codex://` 协议、App Server 接口和部分原生控件。开发环境的 CLI 版本为 `0.180.0-alpha.5.1`。版本变化可能影响项目同步、侧聊定位和运行提示。标题重名、控件不可用或引用缺失时，定位可能失败或只能定位到附近轮次。运行提示来自本机状态及日志推断。

## 更新、恢复和卸载

升级前从奶蛙菜单退出，备份 `state.json` 和个人待办，再将新版完整解压到原目录。运行 `Restore.cmd` 可恢复上一份布局。运行 `Uninstall.cmd` 会退出工具并移除它创建的快捷方式，保留程序及个人数据。

## 从源码构建

在 Windows x64 的 PowerShell 中进入仓库根目录，执行以下命令。构建需要系统的 .NET Framework 编译器和 WebP 解码支持。

```powershell
.\build.ps1
.\CodexTree.exe
```

运行 `python -B tests/smoke.py` 可用合成数据检查长任务和侧聊定位。运行 `.\package.ps1` 可重新构建 Windows 发布包和 SHA-256 校验文件。发布脚本仅收录明确列出的程序、文档及安装文件。
