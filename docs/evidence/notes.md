# 证据说明

2026-12-22，macOS 15.7.3 arm64。本地开发环境。无 Windows 运行器、在线 USB iPhone 或已核验的设备签名组合。未连接交易账户。

| 证据 | 实际结果 |
|---|---|
| restore.log、build.log、tests.log | 13 项目，锁定还原，Release 无警告无错误，34 个 xUnit 用例通过。Simulated 前缀是内存 W3C 和 USB 替身，其余不调用手机 |
| kit.log | Python 3.11.12 + jsonschema 4.25.1，Node 24.24.0。附件离线验证重新执行 |
| npm.log、doctor.json、devices.json | npm ci 后驱动探测，本地服务就绪，USB 0 台。doctor 返回 3。不可用的 Xcode 历史配对记录未计入设备 |
| cli.jsonl、negative.jsonl、smoke.log | 开发包打包、拒绝未签名、显式开发验证、动态安装。离线目标拒绝，旧 runId 拒绝，急停解除，独立 Worker 返回意图。没有执行设备动作 |
| desktop.png | 从发布版 Avalonia 实际窗口 RenderTargetBitmap 导出，开发数据目录路径含空格与中文，未注入设备 |
| ios.log | iPhoneOS 18.4 SDK，Fixture 和 WDA Runner arm64 未签名构建。Xcode 成功不代表真机通过 |
| mac-publish.log、win-publish.log、archives.log、SHA256SUMS | 自包含发布、架构、DMG 和 ZIP 校验。Windows 仅交叉发布 |

## 开发中已修复

- IPC 首测重复释放导致 ObjectDisposedException。改为流保留管道所有权，由最外层关闭。
- JsonSchema.Net 7.4.0 与 .NET 10 JsonNode 组合发生字符串类型异常。切换 9.7.3 和 JsonElement 后原负例和正例通过。
- 初次 Xcode 生成空产品名 .app。设置 PRODUCT_NAME 后构建成功。AppIntents 元数据跳过提示与本测试应用无关。
- 首次 Mac 打包的 lipo 参数顺序错误已修正。重新校验四个可执行文件架构和 Info.plist。
- 开发身份计数 3，未选择团队，未使用私钥。WDA 签名、预装包、DDI、App Store 或 Developer ID 发布均未核验。
