# 参与开发

提交前阅读 [SECURITY.md](SECURITY.md)。普通问题请写明系统、程序版本、发生步骤、期望行为与实际结果。用示例地址 `192.0.2.10` 代替真实 IP。

## 贡献许可

本项目采用 [AGPL-3.0-only](LICENSE)。请仅提交你有权按该许可提供的贡献。引用他人作品时请注明来源、版权与许可条款，并保留所需声明。

## 代码位置

| 路径 | 作用 |
| --- | --- |
| src/Shell.cs、src/Art.xaml | WPF 页面、确认窗口和导航 |
| src/Engine.cs | 档案、SSH 传输、配置生成与测速 |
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
