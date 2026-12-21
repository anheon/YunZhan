# 云栈 · YunZhan 2.0

**在一个 Windows 窗口里管理自己的 Debian VPS，比较从本机到节点的网络表现，并导出 Mihomo 配置。**

开发预览版 · Windows x64 · 中文界面 · [使用指南](docs/guide.md) · [验证范围](docs/testing.md) · [正式版本](https://github.com/anheon/YunZhan/releases)

![云栈 2.0 离线演示，显示四种协议的独立管理入口](docs/preview.png)

## 先试用

打开云栈，选择 **离线演示 → 部署协议 → 全选 → 检查并继续**。回到管理页，可对比模拟测速、查看趋势或单独停用一个协议。演示不会连接服务器，也不会修改真实档案。

## 管理自己的主机

1. 仅使用你有权完全管理的专用空白 Debian 主机。先保留主机快照和私钥。请勿在承载其他业务的主机上安装。
2. 在「我的服务器」添加档案。只勾选需要的协议，可稍后追加。确认 SSH 主机指纹和预检结果后，再确认部署。
3. 在服务器详情中选择「网络测速」或「导出配置」。软件不接管系统代理，不安装额外管理面板，也不更改云防火墙。
4. 在「监控与记录」手动刷新。按需在「软件设置」开启自动采集。Windows 应用完全关闭后不采集。

| 协议 | 网络 | 使用说明 |
| --- | --- | --- |
| Hysteria 2 | UDP | 保留 1.5 的目录和服务身份 |
| WireGuard | UDP | 用户态端点，每台主机一个客户端身份 |
| VLESS | TCP | REALITY 与 Vision，需要独立且获授权的 TLS 1.3 站点 |
| AnyTLS | TCP | 使用证书指纹与独立凭据 |

## 环境与升级

- Windows 10 22H2 或 Windows 11 x64，.NET Framework 4.8、Windows 自带 SQLite。真实操作需要 Windows OpenSSH 客户端。测速需选择可信的本地 Mihomo。
- Debian 12 或 13，amd64 或 arm64，独立公网 IPv4、systemd、Python 3.11+、curl、tar、OpenSSL、ip、ss、nft、bash。以 root 登录或使用 Lightsail 的 admin 和免密 sudo。
- 固定来源为默认值。动态 IP 会扩大指定服务端口的 IPv4 来源范围。请按需单独限制云防火墙。
- 1.5 的档案会在首次启动时复制到新版档案。请先备份，迁移后重新检查节点。旧版无法管理新增协议，请勿交替写入同一台主机。
- 安装版和便携版共用当前 Windows 账号的本机数据。二进制文件未签名。预览版建议优先使用便携包。请核对 SHA-256。
- 2.0 的真实 Debian 四协议共存和网络访问仍需验证。请勿上传真实配置、密钥、备份、监控数据库或完整日志。[安全与隐私](SECURITY.md)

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

[使用指南](docs/guide.md) · [版本记录](CHANGELOG.md) · [参与开发](CONTRIBUTING.md) · [第三方组件](THIRD_PARTY.md)

## 许可证与对应源码

Copyright © 2026 YunZhan contributors

自 v1.4.1 起，云栈整体采用 [GNU Affero General Public License 第 3 版](LICENSE)（`AGPL-3.0-only`）。你可以按许可条款使用、修改和再分发本软件。本软件不提供担保。

发行包内的 SOURCE.zip 包含本版完整源码和构建脚本。

v1.4.0 及其预览版已按 MIT 发布，旧版许可保持不变。原有代码的版权及许可声明见 [NOTICE.txt](NOTICE.txt)。第三方组件遵循各自的许可条款。
