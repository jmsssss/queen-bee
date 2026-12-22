# 001 · 单机实施边界与架构

2026-12-22。工程使用 QueenBee 名称，保留 .nxscript、nx、io.navax.fixture 和脚本 ID 以兼容原始契约。

```mermaid
flowchart LR
  UI[Avalonia MVVM] -->|当前用户 IPC| A[.NET Generic Host Agent]
  CLI[nx] -->|当前用户 IPC| A
  A --> D[Domain 与策略]
  A --> S[单连接串行事务 SQLite WAL]
  A --> P[脚本校验与参数快照]
  A <-->|独立标准流| J[每实例 Jint Worker]
  A --> I[IDeviceDiscovery / IDeviceDriver]
  I --> H[Mac 或 Windows 检测]
  I --> U[usbmux USB 与配对检测]
  I --> X[回环 Appium XCUITest]
  X --> T[RemoteXPC]
  T --> W[真机 WDA 与 Fixture]
```

- 没有现有服务可复用。保留 Contracts、Domain、Drivers.Abstractions 的依赖方向。中心租约、WSS、分组和远程急停属于后续 P3，当前 IPC 不对外暴露。100 台是四终端设计目标，未做真机容量承诺。
- Windows 只允许明确 UDID、版本和预装启动。Mac 可显式选择 Xcode 模式。只使用 127.0.0.1:4723，禁用代理和重定向。特权隧道由操作者单独运行，Agent 可管理自己启动的 Appium。Node 工具桥适配锁定的 usbmux 与 RemoteXPC 版本，升级前需重测锁屏、开发模式和隧道注册。只对外返回设备摘要。设备发现按 2.5 秒循环核对，UI 每 3 秒请求状态。极短断开可能未捕获，驱动失败仍按保守状态结算。
- 每个本机设备只有一个活动槽和 8 项有界意图队列。第二个运行返回 BUSY。未实现多个待执行脚本排队。SQLite 通过唯一索引、事务和单连接互斥串行写入，尚无异步写入通道。动作先持久化 DISPATCHING，再发一次点击，随后 UI_COMPLETED，页码递增才能确认。崩溃或断线不确定时转 UNKNOWN，拒绝重新挂载。复核保留证据和追加审计。未实现中心消息消费和全量重放防护。
- 包直接在有界内存中验证，只允许受限 ASCII 路径。SQLite 原子保存原包字节，Worker 只接收入口源码和 JSON，不解压运行文件。参数优先级为默认、分组、设备、本次。schema 校验使用 JsonSchema.Net 9.7.3 的 JsonElement API。只有现有测试控件可交互。500 ms Jint 步预算、750 ms 进程通信看门狗、64 KiB 状态、16 MiB 引擎分配预算。操作系统级资源隔离、单独低权限身份和签名发布尚待实施。
- GUI 采用浅色桌面设备表、版本与自动参数面板、任务表和日志。缺驱动时仍可查看诊断及脚本库。桌面关闭与 Agent 生命周期分离。正式托盘和原生菜单、投屏、多分组、长期日志策略与备份恢复界面尚未完成。
