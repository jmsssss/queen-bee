# Queen Bee 开发记录

## 2026-12-22 · 环境与基线
- macOS 15.7.3 arm64，Xcode 16.3 (16E140)，系统 SDK 8.0.417，Node 22.16.0。原 admin、api、terminal agent 目录为空，未发现仓库历史。
- 已比对独立规划书与 Kit，保留原始契约和离线样例。附件 validation.txt 不计入本次证据。
- Windows、实机闭环和签名发行未验收。优先验证 USB 枚举、RemoteXPC、预装 WDA 和独立脚本进程。

## P0 探测与 P1 基础模块
- 已建 QueenBee.slnx、13 个 .NET 项目和锁文件。SDK 10.0.404、Node 24.24.0 使用项目本地路径。
- Appium 4.1.0 / XCUITest 13.11.2 / WDA 源码 17.6.0 / RemoteXPC 6.2.12。127.0.0.1:4723/status 报 ready，usbmux 有线 0 台。xcdevice 的不可用记录不计入连接数。
- 已编译共享驱动、脚本包校验、Worker。SQLite 以附件为基线，新增安装载荷、配置、运行日志和 outbox。待整合 Agent 与 GUI 并做故障回归。

## P1 本机首次联调
- 修复管道关闭次序、JsonSchema.Net 7 对 .NET 10 节点类型不兼容和 Xcode PRODUCT_NAME 为空问题。升级至 9.7.3 并转为 JsonElement 校验。
- Agent、nx、Avalonia 主窗已联通。见 docs/evidence/desktop.png、doctor.json、devices.json、cli.jsonl。导入两个开发包未重启 Agent。Xcode 编译 Fixture 与 WDA（均未签名）。
- 首批 25 项测试和 5 项模拟 W3C 集成测试通过。3 个模拟设备上下文、2 种脚本、2 个模拟 Appium 会话，未计入实机数。继续验证自包含产物、原始离线脚本和双端打包。

## 本机故障回归与交付
- 追加模拟热拔插、人工核对、急停持久化、旧控制拒绝与版本固定检查。本轮锁定恢复成功，Release 0 警告 0 错误，34/34 测试通过。原 Python 和 Node 检查见 evidence/kit.log。
- 自包含发布增加本机 Appium 托管和关闭检查，桌面支持轮询与退出选项。Windows 交叉发布不计实际启动，设备恢复仍待验证。

## 本轮结论 · 2026-12-22

| 门槛 | Windows x64 | macOS Apple Silicon | 证据 |
|---|---|---|---|
| .NET 与 GUI | 交叉发布 4 个 PE x64 入口，未启动 | 本机锁定还原、编译、桌面、Agent、CLI、Worker 实测 | [构建](evidence/build.log)、[桌面](evidence/desktop.png)、[烟测](evidence/smoke.log) |
| 包与脚本 | 未验证 | 两个样例动态安装，独立 Worker 及签名校验离线通过 | [脚本](evidence/cli.jsonl)、[测试](evidence/tests.log) |
| iOS 与 WDA | 未验证预装启动 | Xcode 16.3 未签名编译通过，未装机 | [iOS](evidence/ios.log) |
| P0 / P1 实机 | 未验证 | USB 0 台，未验证 | [检测](evidence/doctor.json)、[兼容性](COMPATIBILITY.csv) |
| 发布 | 开发 ZIP，未执行原生安装器 | DMG 通过校验，未做开发者发行签名、公证或干净安装 | [制品](evidence/archives.log)、[校验值](evidence/SHA256SUMS) |

本轮实机成功会话 0，真实设备动作 0。Mac 无设备的 doctor 正确返回 NEEDS_ATTENTION。没有使用真实交易账户。无生产或仿真交易适配器，所有交易业务均未接通，缺少独立业务回执依据。

复现命令见 [README](../README.md)。实现与兼容边界见 [决策](decisions/001-architecture.md)。修复记录与测试性质见 [证据说明](evidence/notes.md)。双端 CI 已编写，未触发外部托管运行器。Windows PowerShell、Inno Setup 和 Mac 签名流程均待对应环境执行。

### 下一轮顺序

1. 准备获授权的开发团队、证书、描述文件与 iOS 18+ USB 手机。按 [真机手册](HARDWARE.md) 分别测试签名后的 Fixture 和预装 WDA。
2. 按 T02 在 Mac 关机时完成 Windows 冷启动、拔插、手机解锁重启、Windows 重启和断隧道。分别记录重建会话及人工介入。
3. 同一手机改接 Mac 验证 T03，再上三部真机做 T04。签名到期、灰度切换与撤销分别留证。
4. 补齐本地权限沙箱、SDK 生命周期和剩余能力、托盘与日志轮转，验证 Windows 安装卸载。随后进入 P2 的 5 台并发与 P3 混合终端。100 台、500 条模拟记录、24/72 小时尚未压测。

## 第二轮 · 2026-12-22 · P0 与 P1
- 复查 macOS 本机，usbmux 有线 0 台，未发现可执行 Windows 环境。仍无实机结论。未使用本机签名身份。
- 锁定并分平台暂存 Node 24.24.0 与 Appium 依赖。Mac 移除开发工具 PATH 后服务仍可启动，Windows Node 与原生隧道组件已做 PE 架构检查。
- USB 检测绑定物理 USB 连接与注册表创建时间，排除无线与歧义记录。增加指定两个 Bundle 的安装状态及开发者模式检测。
- 恢复检测保留活动只读会话直至显式检测到故障，替换时校验新隧道、会话和租约。首次 39 个 .NET 测试、3 个 Node 模拟单元通过。继续验证离线回放和最终制品。

### 0.2.0 最终结果

- 锁文件还原成功。[Release 构建](evidence/r2/build.log) 0 警告、0 错误。[.NET 测试](evidence/r2/tests.log) 44/44。[USB 辅助逻辑](evidence/r2/usb-tests.log) 3/3。[契约和 SQLite](evidence/r2/verify.log)、[原始 PageFlow](evidence/r2/pageflow.log) 通过。测试中的 USB、W3C、多会话与断开均为模拟。
- [macOS 发布](evidence/r2/mac-publish.log)与 [Windows 交叉发布](evidence/r2/win-publish.log)成功。[DMG 与 ZIP](evidence/r2/archives.log)和 [SHA-256](evidence/r2/SHA256SUMS) 校验通过。[Windows 静态检查](evidence/r2/zip-audit.log)包括四个入口、Node、运行库、样例及原生依赖。未在 Windows 启动或生成 Inno 安装器。0.1.0 制品仍保留。
- 桌面增加随包 Agent 启动和排空、托盘、诊断、导入示例与离线回放。Mac 限制 PATH 为系统目录，使用含中文和空格的独立数据路径。[原生桌面](evidence/r2/desktop.png)与 [无显示器检查](evidence/r2/headless.log)均能启动服务、导入样例并退出，4723 已释放。显示器休眠曾导致 [Avalonia.Native -6661](evidence/r2/display-asleep.log)，唤醒后[原生复测](evidence/r2/desktop.log)通过。无显示器模式仅为显式测试入口。托盘菜单交互未做人工验收。
- [四个离线场景](evidence/r2/replay.jsonl)均在无 Agent 时由真实 Worker 运行，设备动作 0。[动态安装验证](evidence/r2/portable.json)使用发布版 Agent 与 nx。临时把只读样例清单改为 1.1.0，和 1.0.0 同时安装，独立回放新包，卸载新版后确认旧版保留且 PID 未变。未做真机灰度或状态迁移。
- [真实主机诊断](evidence/r2/doctor.json)确认 BUNDLED、Appium 4.1.0、USB 0 台、WDA 签名和会话未验证。doctor 退出 3。[设备列表](evidence/r2/devices.json)为空。三种恢复和 session 对不存在的设备均返回 [OFFLINE](evidence/r2/negative.jsonl)。真实会话与真机动作均为 0。
- 详见 [本轮决策](decisions/002-portable.md)、[运行说明](../README.md)、[验收矩阵](ACCEPTANCE.csv)、[兼容性表](COMPATIBILITY.csv)。已扩展 CI，未运行托管双平台工作流。

### 后续门槛

1. 按 [真机手册](HARDWARE.md) 准备授权签名、已安装 WDA 与 Fixture，在 Windows 原生主机完成 T01 和 T02。Mac 全程关机，记录独立启动、USB 拔插、重启、隧道重建及任何人工操作。
2. 同一手机改接 Mac 后完成 T03。再做三手机 T04，验证参数、停止、断线、隔离和独立日志。两端均确认新脚本无需重编译。
3. 补齐系统资源与权限隔离、日志轮转、迁移失败恢复、脚本生命周期、设备待执行队列及发布签名。P2 从 5 台真机起测，后续多终端统一管理与 100 台容量均未验收。

## 第三轮 · 2026-12-22 · 本地调度与恢复

- 重新检查环境和工作区，.NET 10.0.404、Node 24.24.0。当前 [USB 枚举](evidence/r3/usb.log) 仍为 0 台，未使用签名身份。
- 0.2.0 仅有单次运行的意图队列。此轮保留直接运行的忙时拒绝语义，新增显式按设备排队、过期、急停撤销及重启失效，单列离线测试证据。

### 0.3.0 交付与验证

- Agent 在 Scheduling.cs 引入按设备 FIFO。Storage 增加 002.sql、Reservations.cs 和只读检查。CLI 支持 run --enqueue、queue、dequeue 和按设备 report。Avalonia 主窗增加加入队列、统计、截止时间、单项撤销和只读数据库检查。命令与策略详见 [README](../README.md) 和 [003](decisions/003-scheduling.md)。
- [锁定还原](evidence/r3/restore.log)、[Release 编译](evidence/r3/build.log)成功，0 个警告、0 个错误。首轮日志测试有 xUnit2031 警告，已改为 Assert.Single 的谓词重载。[.NET 测试](evidence/r3/tests.log) 57/57 通过，含新加的 13 项。[USB 辅助测试](evidence/r3/usb-tests.log) 3/3，[原始 PageFlow](evidence/r3/pageflow.log) 和 [契约 SQLite](evidence/r3/verify.log) 通过。
- 新增队列测试覆盖同设备等待顺序、租约更新、版本锁定、撤销、超时、16 个竞争请求争抢 8 个等待位、连接变化、回执不明、重启取消、数据库备份和迁移失败回滚。独立测试使用 5 个真实 Jint 子进程和模拟设备会话，停止一台后其未确认动作进入待核对，另 4 项成功，第二台排队的只读任务随后完成。真实设备动作 0。
- Mac 上从 0.2.0 隔离测试库另复制一份升级。核对 [升级前 v1](evidence/r3/before.json)、[迁移后 v2](evidence/r3/after.json)、[自动备份 v1](evidence/r3/backup.json) 均通过只读检查。原测试库未改动。[IPC 调用](evidence/r3/commands.jsonl)包括队列空表、拒绝失效请求、急停和解除。[诊断日志](evidence/r3/journal.jsonl)只保留时间、操作类别、返回码和耗时。
- [Mac arm64](evidence/r3/mac-publish.log)实测原生[启动退出](evidence/r3/desktop.log)、[截图](evidence/r3/desktop.png)、[无显示器启动](evidence/r3/headless.log)、[独立回放](evidence/r3/replay.jsonl)和[脚本升级卸载](evidence/r3/portable.json)通过。未做干净安装、原生睡眠唤醒长测、托盘人工交互、发行签名或公证。Windows 只有[交叉发布](evidence/r3/win-publish.log)和 [ZIP 静态校验](evidence/r3/zip-audit.log)，未执行原生运行与装卸。两端[压缩包检查](evidence/r3/archives.log)及 [SHA-256](evidence/r3/SHA256SUMS)通过。
- [Mac 实际诊断](evidence/r3/doctor.json)显示随包 Appium 4.1.0 在线、USB 0 台、签名和 WDA 会话未验证。doctor 返回 3。没有使用 Apple 开发身份，Windows 独立工作、Mac 关机见证、两端 WDA、拔插、重启、多真机均待验收。

### 离线容量抽样

本机 macOS 15.7.3 arm64，.NET 10.0.15，Release 测试进程。以下结果只衡量指定代码路径，时间窗见各 JSON。使用 QB_BENCH_DIR 指向已存在的输出目录运行 dotnet test -c Release --no-build 可重新采样。

| 场景 | 样本量 | P50 | P95 | P99 | 边界 |
|---|---:|---:|---:|---:|---|
| [队列提交](evidence/r3/scheduler.json) | 200 | 2.464 ms | 2.738 ms | 5.375 ms | 100 个模拟执行上下文，内存 SQLite，直接调用 Agent，无系统 IPC、真机或真实 Worker |
| [500 行设备筛选](evidence/r3/filter.json) | 500 | 0.043 ms | 0.047 ms | 0.050 ms | 共用数据筛选函数，未测原生表格渲染与交互 |

调度测试在 100 个运行项、200 个等待项时发起一次本机急停，调用返回约 0.934 ms。排空后逐台确认 300 项已取消、后续启动 0 项。只有一次急停样本，不能得出急停 P95。未测 100 台真机吞吐量、500 个并发实例或 24/72 小时长稳。

### 下一阶段

1. 优先按 [真机验收手册](HARDWARE.md) 在 Windows x64 原生主机验证 USB 和预装 WDA，在 Mac 关机条件下测试重插和设备重启。随后同一手机改接 Mac，逐步扩大到 3 台和 5 台。
2. 加强 Worker 系统权限与资源约束，补齐脚本状态迁移、参数模板、运行中灰度切换及多终端控制协议。
3. 继续优化长历史查询、专用异步写入通道、日志留存与人工恢复流程。对照 [16 项验收矩阵](ACCEPTANCE.csv) 与 [兼容性表](COMPATIBILITY.csv) 补测混合终端和容量。

## 第四轮 · 2026-12-22 · 本机设备分组与配置

- .NET 10.0.404、Node 24.24.0，重新枚举 [USB](evidence/r4/usb.log) 仍为 0 台，当前可用空间约 2.5 GiB。保留已发布制品。
- 核对参数合并逻辑、脚本摘要、设备注册、挂载快照和排队调度。推进本地分组、模板、单设备覆盖、批量预览及冻结挂载，真机实验继续单列。

### 0.4.0 交付与验证

- 新增 storage/003.sql、Store 配置读写、Agent 分组与预览、CLI 参数文件选项、BatchWindow 和 BatchViewModel。模板、设备覆盖按脚本包摘要隔离。多选进入确认页，支持全部就绪或仅就绪策略。预览有效 60 秒，单次使用。提交时重新检查并事务保存，实际执行逐台受理。详情见 [004](decisions/004-configuration.md) 和 [运行说明](../README.md)。
- 已修复 BatchViewModel 的 CS9124 初始化警告。[锁定还原](evidence/r4/restore.log)和 [Release 构建](evidence/r4/build.log)成功，0 个警告、0 个错误。[.NET 测试](evidence/r4/tests.log) 66/66，新增 9 项配置相关测试。另通过 [3 项 USB 单元测试](evidence/r4/usb-tests.log)、[PageFlow](evidence/r4/pageflow.log)、[契约与 SQLite](evidence/r4/verify.log)。
- 离线测试覆盖单机参数差异、模板作用域、预览失效、全组阻塞、部分就绪、急停、未知成员更新回滚、重开 SQLite 和排队快照。5 个真实 Jint Worker 的设备端为模拟会话。[100 个调度上下文](evidence/r4/scheduler.json)与 [500 条筛选](evidence/r4/filter.json)仅为模拟记录，均不能折算成真机吞吐或 GUI 渲染时延。
- [Mac arm64 发布](evidence/r4/mac-publish.log)通过。用上轮隔离测试库副本验证 [v2 原状态](evidence/r4/before.json)、[迁移后 v3](evidence/r4/after.json) 与 [v2 自动备份](evidence/r4/backup.json)，完整性均正常。[真实主窗口](evidence/r4/desktop.png)及 [原生配置窗口](evidence/r4/configuration.png)启动并读到中文模板，原生测试前保持显示器唤醒。[无显示器检查](evidence/r4/headless.log)另行通过。[发布版集成检查](evidence/r4/portable.json)使用带中文和空格的参数路径，验证模板增删、版本隔离、动态安装与卸载。核对 [IPC 日志](evidence/r4/journal.jsonl)未包含样例参数或模板名。未实测已接设备时的 GUI 操作。
- [Windows 首轮打包](evidence/r4/win-first-attempt.log)在四个程序交叉发布成功后，npm 暂存遇 ENOSPC。清理生成的中间文件。用 packaging/assemble-windows.py 直接从已校验的上一版 ZIP 流式读取相同的 tools/ios，先核对旧包 SHA-256、两份锁文件和辅助脚本。其余采用本轮程序、验证工具和样例。见[重新组包日志](evidence/r4/win-publish.log)。校验 [297 个发布文件与 0.4.0 版本](evidence/r4/zip-audit.log)后移除未完成的 Windows 临时目录。本轮 Windows 交付为 ZIP，未实测启动、安装、卸载。两端 [压缩包检查](evidence/r4/archives.log)及 [SHA-256](evidence/r4/SHA256SUMS)通过。保留历史开发包。两端 CI 已更新，未触发外部运行。
- [主机诊断](evidence/r4/doctor.json)随包 Appium 在线，USB 真机 0 台，WDA 签名和会话未验证。无签名操作。真实会话 0，真实设备动作 0。[发布版命令](evidence/r4/commands.jsonl)中缺失分组、参数越界、离线请求均被拒绝。4 个 [Worker 离线回放](evidence/r4/replay.jsonl)通过。

复现流程为 dotnet restore --locked-mode、dotnet build -c Release --no-restore、dotnet test -c Release --no-build，分别调用 packaging/publish.sh osx-arm64 和 packaging/publish.sh win-x64。低空间备用组包命令为 Python 3.11 执行 `python3 packaging/assemble-windows.py artifacts/0.3.0/QueenBee-win-x64-dev.zip docs/evidence/r3/SHA256SUMS artifacts/0.4.0/win-x64 artifacts/0.4.0/QueenBee-win-x64-dev.zip`。该命令要求本次已完成四个程序的 dotnet publish，目标 ZIP 尚未创建，且缓存校验全部匹配。默认发布流程仍使用锁文件还原。

### 下一阶段

1. 对照 [真机手册](HARDWARE.md) 和 [兼容性表](COMPATIBILITY.csv) 验证 Windows 原生独立 USB、预装 WDA、Mac 关机、重启和拔插，同手机改接 Mac 后再上多机，复测本轮分组和模板。
2. 继续加强系统级 Worker 权限、资源限制和本地异步存储。补齐分组成员编辑、模板更新的桌面入口及脚本状态迁移。
3. 后续跨终端管理、严格批次执行协议、容量与长稳测试将继续单独验收。参见 [验收表](ACCEPTANCE.csv)。构建磁盘余量不足，重新全量打包前应预留更多空间。

## 2026-12-22 · Windows 开发交接

- 准备 0.4.0 源码、依赖锁文件、CI、原始规划书和展开后的完整 Kit，新增 [Windows 开发交接](WINDOWS.md)。保留空的 admin、api 和 terminal agent 目录位置。
- Git 工作树排除构建制品、依赖缓存、SQLite 数据、证书和私钥。公开证据中的本机绝对路径和 Agent ID 已脱敏，原始文件在 Mac 本地保留。原始开发包哈希对应此前制品，不代表重新打包后哈希必须相同。
- Windows 接手后优先记录原生构建与验收结果。Windows USB 独立真机、Mac 关机、WDA 会话和 100 台真机容量仍未验证。

### Windows CI 首次原生回归

[首轮 Windows Server 2022 x64 运行](https://github.com/jmsssss/queen-bee/actions/runs/51056089001/job/157640166686) 完成编译，.NET 通过 62/66。取消回调可能同步执行结束逻辑，造成急停撤销数量或单机停止原因不正确。另有两项迁移测试在删除临时备份时遇到文件占用。

本次修复在取消执行器前先记录队列撤销，遍历设备快照，并在数据库操作异常时仍尝试取消运行。迁移副本连接禁用 SQLite 连接池。保留测试断言，Mac 上四个相关用例已通过。最新 Windows 打包和窗口烟测以 [Actions](https://github.com/jmsssss/queen-bee/actions/workflows/desktop.yml) 对应提交的结果为准。CI 未连接 iPhone。此前本地开发包不含本修复，请从 main 构建。

### Windows x64 原生 CI 复测通过

修复提交 80d7b51 在 GitHub Windows Server 2022 上编译 0 警告、0 错误，66/66 .NET 测试通过。便携版、Inno Setup 开发安装器和桌面截图已经生成。Mac 从 GitHub 重新克隆后，锁定还原、Release 编译及 66 项测试也均通过。[原生检查、制品链接和跨平台脚本摘要差异](evidence/windows-ci.md)已记录。下一步在实际 Windows 主机上执行干净安装、卸载、Mac 关机条件下的 USB 和预装 WDA 验收。Windows 运行器未连接实机。
