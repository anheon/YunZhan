# 第三方组件与外部服务

云栈 v2.0.3 整体采用 AGPL-3.0-only。旧版代码声明见 [NOTICE.txt](NOTICE.txt)。下列组件遵循各自的许可条款。安装版与便携版均不附带下列软件、GeoIP / GeoSite 数据或云服务凭据。

Windows 安装程序由 [NSIS 3.13](https://nsis.sourceforge.io/Download) 生成，使用 zlib 压缩。NSIS 安装运行时及 zlib 压缩模块由 NSIS 贡献者提供，遵循 zlib/libpng 许可。

| 组件 | 使用方式 |
| --- | --- |
| [sing-box](https://github.com/SagerNet/sing-box/releases/tag/v1.14.10) | 经用户确认部署后由 VPS 下载，版本和校验值见 src/remote.py |
| [Mihomo](https://github.com/MetaCubeX/mihomo) | 用户在本机自行选择已安装的程序，用于可选测速及配置验证 |
| [Windows OpenSSH](https://github.com/PowerShell/Win32-OpenSSH) | 由 Windows 提供的 SSH 客户端 |
| [.NET Framework](https://dotnet.microsoft.com/download/dotnet-framework) | Windows 构建及运行环境 |

测速向 Cloudflare 请求出口信息，根据模式选择不下载样本或下载 5 MB、30 MB 样本。导出配置包含国内 DoH、系统 DNS 和经节点访问的 DNS 服务。请在导入前查看生成的配置。各组件及服务由各自的提供方维护。
