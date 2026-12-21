# 云栈 2.0 验证范围

## 可重复执行的检查

- 在 Windows x64 运行 `.\build.ps1 -Test`，编译程序和独立测试窗口，测试凭据处理、SSH 进程通信、旧档案迁移、四协议演示、SQLite 增量、备份恢复和篡改拒绝。截图与虚拟配置位于 build/test。
- 随后自动运行 84 项 Python 离线测试，模拟远端命令、模式切换、异常回滚、同机规则和各协议生命周期。不会登录 VPS。
- 可选运行 python -X utf8 tests/check_cores.py --download。脚本核验固定版本 Windows 官方发布包，在临时目录使用 OpenSSL 生成一次性证书，运行 sing-box check 和 Mihomo -t。也可按顺序传入本机 Mihomo 与 sing-box 路径。它不启动代理或接入服务器。
- 组合订阅使用 build/test/all.yaml。在测试目录放入可信的 GeoSite 和 Country 数据后，使用 Mihomo 的配置检查模式验证。仅用虚拟凭据。
- 打包脚本核对内嵌资源、版本和源码包。安装、升级与卸载冒烟测试只在 GitHub 托管的临时 Windows 工作机运行。

## 实机边界

1.4 系列在一台 Lightsail Debian 13.8 x86_64 主机上实际验证过 HY2 部署、导出、修复、卸载、重装与恢复。不能据此推断新版四协议的连通性。

2.0 在 Debian 13 x86_64 的临时网络命名空间内，用 sing-box 1.14.10 和临时凭据启动四个服务。使用本地 HTTP 样本和 TLS 测试站点，四种协议各完成三次 256 KiB 内容核对。WireGuard 首轮曾超时，单独复测和四协议复测均通过，原因未确定。这些结果不能用于比较公网性能。

还需在授权的独立主机上验证公网握手、完整 systemd 部署与重启恢复、系统计数器、两种 nftables 结构、长时间采集、真实下载、跨设备导入，以及 Debian 12 和 ARM64 兼容性。不要用正在承载业务的主机测试。
