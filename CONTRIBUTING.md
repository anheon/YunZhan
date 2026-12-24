# 参与开发

提交前阅读 [SECURITY.md](SECURITY.md)。普通问题请写明系统、程序版本、发生步骤、期望行为与实际结果。用示例地址 `192.0.2.10` 代替真实 IP。

## 贡献许可

本项目采用 [AGPL-3.0-only](LICENSE)。请仅提交你有权按该许可提供的贡献。引用他人作品时请注明来源、版权与许可条款，并保留所需声明。

## 代码位置

| 路径 | 作用 |
| --- | --- |
| src/Shell.cs、src/Art.xaml | WPF 页面、确认窗口和导航 |
| src/Engine.cs | 档案、SSH 传输、配置生成与测速 |
| src/Updates.cs | 客户端更新检查、包校验和退出时替换 |
| src/SshKeyFile.cs | 本地私钥文件格式、权限检查与确认修复 |
| src/SshIdentity.cs | SSH 私钥文件选择、旧版加密私钥兼容和会话文件清理 |
| src/SshPrompt.cs | SSH 主机指纹确认和密码输入窗口 |
| src/Workspace.cs、Health.cs、Operations.cs | 首页、监控、服务清单、部署和批量管理 |
| src/NodeImport.cs、Share.cs、QrEncoder.cs | 导入节点、分享界面及本地二维码生成 |
| src/LoginMemory.cs | 本次运行的 SSH 登录凭据及登录助手通信 |
| src/Protocols.cs、Client.cs、SpeedTest.cs | 协议模型、Mihomo 导出和测速 |
| src/DataCenter.cs、Backup.cs、History.cs | 档案迁移、备份、历史和保留周期 |
| src/remote.py | 嵌入程序的 Debian 管理脚本模板 |
| src/icon.ps1、src/YunZhan.ico | 图标生成脚本和构建资源 |
| tests/Test.cs | Windows 进程通信、DPAPI 和离线界面测试 |
| tests/test_remote.py | 服务端逻辑模拟与客户端请求联调 |
| installer/YunZhan.nsi | NSIS 中文安装与卸载向导 |
| tests/installer.ps1 | 在 GitHub 临时 Windows 工作机上执行的安装测试 |

## 验证改动

在 Windows x64、PowerShell 7 和 Python 3.11+ 下运行 `.\build.ps1 -Test`。确认 Windows 程序返回成功，Python 没有失败或跳过。测试输出位于 `build/test`。单独先运行 Python 时，跨语言联调用例可能因缺少请求样本而跳过。

改动涉及远端写入时，请补充失败场景，检查旧档案兼容性、重复执行和回滚行为。真实主机验证仅在独立且授权的环境执行，不要把 SSH 凭据放入 CI。

提交前运行 `git diff --cached --check` 和 `git diff --cached --name-only`。只提交必要文件。PR 中写明改动、测试结果、未验证的场景和可能影响的已有配置。

## 自动发布 Windows 版本

每次修复都要递增版本号，并在 PR 中写明旧版本和新版本。兼容性修复递增补丁号（`vX.Y.Z → vX.Y.(Z+1)`），新增兼容功能递增次版本号并将补丁号归零，不兼容改动递增主版本号并将其余两段归零。合并前重新核对主分支，确保新版本高于当前版本，避免复用已发布的版本号。

在同一个修复 PR 中更新 `installer/YunZhan.nsi` 的 `VERSION`（三段数字），同步程序、打包脚本、安装测试及文档中的版本号，并在 `CHANGELOG.md` 顶部添加对应的 `## vX.Y.Z` 小节。仅调整文档或测试、未修复程序问题时可保留版本号。

可用 `python -X utf8 tests/test_release.py` 离线验证发布规则，打包后运行 `python -X utf8 scripts/release.py check` 核对发行文件。

合并 PR 或直接推送到本仓库的 `main` 后，工作流会比较整次推送前后的版本。只有版本升高、Windows 构建和测试全部通过，才会进入有写权限的发布任务。PR、其他分支和手动运行工作流均不会发布。

发布任务下载本次测试通过的产物，校验摘要，确认没有同版或更高版本的标签及 Release（含草稿），然后在受测提交上创建标签，按更新记录发布安装包、便携包和 `SHA256SUMS.txt`。无需预先打标签。主分支构建产物保留 7 天。

发布失败时先查看 Actions 日志及仓库的标签、草稿和已发布版本。没有同版或更高版本记录时，可重跑原来的主分支推送任务。已有记录会跳过，请人工核对。需要修复已发布的程序时递增版本号。
