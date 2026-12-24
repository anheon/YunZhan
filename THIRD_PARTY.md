# 第三方组件与外部服务

云栈 v3.2.0 整体采用 AGPL-3.0-only。旧版代码声明见 [NOTICE.txt](NOTICE.txt)。下列组件遵循各自的许可条款。程序包含下面说明的二维码编码器。安装版与便携版不附带代理内核、GeoIP / GeoSite 数据或云服务凭据。

Windows 安装程序由 [NSIS 3.13](https://nsis.sourceforge.io/Download) 生成，使用 zlib 压缩。NSIS 安装运行时及 zlib 压缩模块由 NSIS 贡献者提供，遵循 zlib/libpng 许可。

| 组件 | 使用方式 |
| --- | --- |
| [sing-box](https://github.com/SagerNet/sing-box/releases/tag/v1.14.10) | 经用户确认部署后由 VPS 下载，版本和校验值见 src/remote.py |
| [Mihomo](https://github.com/MetaCubeX/mihomo) | 用户在本机自行选择已安装的程序，用于可选测速及配置验证 |
| [Windows OpenSSH](https://github.com/PowerShell/Win32-OpenSSH) | 由 Windows 提供的 SSH 客户端 |
| [.NET Framework](https://dotnet.microsoft.com/download/dotnet-framework) | Windows 构建及运行环境 |

测速向 Cloudflare 请求出口信息，根据模式选择不下载样本或下载 5 MB、30 MB 样本。导出配置包含国内 DoH、系统 DNS 和经节点访问的 DNS 服务。请在导入前查看生成的配置。各组件及服务由各自的提供方维护。

## 内置二维码编码器

src/QrEncoder.cs 改编自 [QRCoder v1.4.3](https://github.com/Shane32/QRCoder/blob/cecf2066d3f3a74b142aaa7c8d9f744c4673118c/QRCoder/QRCodeGenerator.cs)。保留字节输入的矩阵生成逻辑，适配 .NET Framework 编译器。二维码在本机绘制。

The MIT License (MIT)

Copyright (c) 2013-2018 Raffael Herrmann

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
