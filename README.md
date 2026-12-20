# 云栈 · YunZhan

**在 Windows 上管理自己的 Debian VPS，导出一份国内直连、海外走 Hysteria 2 的 Mihomo 配置。**

云栈把检查主机、部署单节点、验证出口、备份与卸载放在一个中文桌面窗口里。第一次使用可以打开离线演示，不需要服务器、密钥或云账号。

**[下载安装版 EXE](https://github.com/anheon/YunZhan/releases/download/v1.4.1/YunZhan-v1.4.1-Setup-x64.exe)** · [下载便携版 ZIP](https://github.com/anheon/YunZhan/releases/download/v1.4.1/YunZhan-v1.4.1-win-x64.zip) · [校验值](https://github.com/anheon/YunZhan/releases/download/v1.4.1/SHA256SUMS.txt) · [全部版本](https://github.com/anheon/YunZhan/releases)

![云栈工作台，包含添加服务器、离线演示和常用工具](docs/preview.png)

## 快速开始

1. 两个版本都适用于 Windows 10/11 x64，使用 .NET Framework 4.8。安装包和主程序尚未签名。下载后可用 PowerShell 的 `Get-FileHash .\YunZhan-v1.4.1-Setup-x64.exe -Algorithm SHA256` 对照校验值。便携版请替换成 ZIP 文件名。
2. **安装版**双击 Setup，按中文向导安装，之后从开始菜单搜索「云栈 VPS 助手」。**便携版**解压后直接打开 `YunZhan.exe`。两版共用当前 Windows 账号的档案。切换前请退出正在运行的版本。
3. 点击 **离线演示 → 检查连接 → 一键部署 → 预览配置**。演示中的地址、速度都是示例，关闭程序就会清空。
4. 准备好专用空白主机后，按[使用指南](docs/guide.md)添加服务器。首次连接先核对 SSH 主机指纹，部署前确认主机和端口。

## 部署前先确认

| 项目 | 要求 |
| --- | --- |
| 电脑 | Windows 10 / 11 x64，建议安装 .NET Framework 4.8。真实连接需要 Windows OpenSSH 客户端 |
| 服务器 | 自己有权管理的全新 Debian 12 / 13，amd64 或 arm64，systemd，独立公网 IPv4 |
| 登录 | root SSH，或 Lightsail Debian 的 admin 账号与免密 sudo |
| 依赖 | Python 3.11+、curl、tar、openssl、ip、ss、nft、bash，服务器可访问 GitHub 发布资源 |
| 访问范围 | 单用户、单个来源公网 IPv4。云防火墙需要单独放行相应来源和 UDP 端口 |
| 可选测速 | 本机可信的 Mihomo 可执行文件。测速会核对 Cloudflare 所见的公网出口并下载 5 MB 样本 |

**请勿在承载现有业务的主机上试装。** 部署会在服务器下载并校验 sing-box，写入 `/opt/yunzhan-hy2`，新建 systemd 服务和专属 nftables 规则。不能识别所有第三方服务，建议先做主机快照。程序不会替你开通云资源、调整云防火墙或切换系统代理。

## 日常使用

- **导出配置** 生成含密码的 YAML。将它作为新的本地订阅手动导入支持 Hysteria 2 的客户端，使用规则模式。保留原订阅以便切回。
- **备份与恢复** 使用 Windows DPAPI 加密档案。请保留创建备份的电脑、Windows 账号和原 SSH 私钥。备份不包含私钥或服务器文件。
- **检查并修复** 按当前 SSH 来源更新白名单并重启专属服务。若更换网络，还要核对云防火墙。
- **卸载节点** 会让旧配置失效。重新部署后需要重新导出配置和备份。
- **卸载 Windows 应用** 在「设置 → 应用」找到「云栈 VPS 助手」并卸载。此操作保留本地档案、SSH 密钥和服务器节点。

不要把真实 YAML、私钥、备份、主机地址、完整日志或未打码的截图上传到 GitHub。详见[安全与隐私](SECURITY.md)。

## 从源码构建

在 Windows x64 上打开 PowerShell 7，进入仓库根目录。构建使用 .NET Framework 自带的 C# 编译器。只运行客户端无需安装 Python。

```powershell
# 生成 build\YunZhan.exe
.\build.ps1

# 需要本机有 python.exe 3.11+，先验证 Windows，再执行服务端模拟测试
.\build.ps1 -Test

# 从 SourceForge 下载并校验 NSIS 3.13，在 dist 生成安装包、便携包及校验文件
.\scripts\package.ps1 -DownloadNSIS

# 如果已有 NSIS，也可以指定本地编译器
.\scripts\package.ps1 -MakeNSIS 'C:\Tools\NSIS\Bin\makensis.exe'
```

测试用虚拟凭据、模拟命令和独立的 WPF 界面。测试不会登录真实主机。请勿直接在 VPS 上执行 `src/remote.py`，它是由客户端在运行时填入请求的脚本模板。

## 项目状态

**v1.4.1** 提供安装版和便携版。1.4 系列已在一台 AWS Lightsail Debian 13.8 x86_64 上通过实际图形界面完成部署、修复、卸载、重装和恢复。ARM64、Debian 12、其他云厂商及长时间运行仍需验证。详见[测试范围](docs/testing.md)。

[使用指南](docs/guide.md) · [版本记录](CHANGELOG.md) · [参与开发](CONTRIBUTING.md) · [第三方组件](THIRD_PARTY.md)

## 许可证与对应源码

Copyright © 2026 YunZhan contributors

自 v1.4.1 起，云栈整体采用 [GNU Affero General Public License 第 3 版](LICENSE)（`AGPL-3.0-only`）。你可以按许可条款使用、修改和再分发本软件。本软件不提供担保。

[查看 v1.4.1 完整源码与构建脚本](https://github.com/anheon/YunZhan/tree/v1.4.1) · [下载对应源码 ZIP](https://github.com/anheon/YunZhan/archive/refs/tags/v1.4.1.zip)

v1.4.0 及其预览版已按 MIT 发布，旧版许可保持不变。原有代码的版权及许可声明见 [NOTICE.txt](NOTICE.txt)。第三方组件遵循各自的许可条款。
