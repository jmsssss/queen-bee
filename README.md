# Queen Bee 0.4.0

**从 Windows 继续开发**　先看[克隆、编译与真机验收](docs/WINDOWS.md)。仓库包含[项目规划书](NavaX_Device_Automation_Codex.md)、[原始 Kit](NavaX_Device_Automation_Codex_Kit/README.md)和[完整开发记录](docs/PROGRESS.md)。开发包需本地构建或从成功的 CI 运行下载。

Windows x64 与 Apple Silicon 共用 C#、.NET 10、Avalonia MVVM 桌面、Agent、脚本契约和驱动。开发版只允许操作自有测试应用 io.navax.fixture。无交易功能、远端代理或模拟设备入口。

已在 macOS 15.7.3 arm64 和 [Windows x64 CI](docs/evidence/windows-ci.md) 构建并启动，两个环境各通过 66 项 .NET 测试。当前 USB 在线 0 台，双端 P0/P1 真机验收均待完成。详见 [开发记录](docs/PROGRESS.md)、[验收表](docs/ACCEPTANCE.csv)、[兼容性表](docs/COMPATIBILITY.csv) 和 [真机手册](docs/HARDWARE.md)。

![macOS 测试模式，USB 列表为空](docs/evidence/r4/desktop.png)

## 直接运行开发包

两包均包含 .NET、Node、Appium、XCUITest、RemoteXPC、两个脚本源码和四个离线场景，无需单独安装 SDK 或执行 npm ci。开发包尚未完成发行签名。请保留完整目录，放到当前用户可写位置供驱动生成缓存。真机还需要 Apple 驱动、配对、开发者模式、已签名安装的 WDA 和 Fixture，以及独立隧道。不要提升 GUI 或 Agent 的权限。

- macOS 从 artifacts/0.4.0/QueenBee-osx-arm64-dev.dmg 复制 Queen Bee.app 到本地后打开，或使用下方工作区路径。
- Windows 将 artifacts/0.4.0/QueenBee-win-x64-dev.zip 解压到较短的本地可写路径，双击 QueenBee.Desktop.exe。也可下载 [Windows CI 开发包](https://github.com/jmsssss/queen-bee/actions/runs/51056766678/artifacts/17546351689)。用户主机安装、卸载与真机仍待验收。
- 默认连接当前用户的 Agent。若未运行，桌面自动启动随包 Agent 与本机 Appium。默认新服务为 Observe 模式，只接收可信签名包。已有服务沿用其原模式，请查看环境诊断。退出时仅自动停止本窗口启动的服务。隐藏到托盘会保留任务。

### macOS 本地试用

从本仓库根目录执行。第一条 nx 命令独立运行，无需打开桌面。

```bash
cd "artifacts/0.4.0/osx-arm64/Queen Bee.app/Contents/MacOS"
./nx script replay samples/PageFlow --dev --scenario samples/Replays/advance.json
./QueenBee.Desktop --lab --examples
```

### Windows PowerShell 本地试用

在解压目录执行。以下命令待 Windows 验证。

```powershell
.\nx.exe script replay samples/PageFlow --dev --scenario samples/Replays/advance.json
.\QueenBee.Desktop.exe --lab --examples
```

--lab 仅供隔离测试。新服务启用 --dev --fixture，未设置 QB_HOME 时另用 LocalApplicationData/QueenBee-Dev。--examples 导入已审阅的随包样例。也可通过文件菜单导入，选择脚本后打开离线回放并选取 samples/Replays 下的 JSON。PageFlow 对应 advance、at-limit、lost，DeviceInfo 对应 info。回放在独立 Jint Worker 中比对意图与结果。REPLAY_MATCH 只表示预期吻合，lost 的预期即为 unknown。所有回放标记 OFFLINE_REPLAY，真实动作数为 0。

### macOS 直接运行 Agent 和诊断

先退出桌面。两个终端从仓库根目录分别执行下列命令。普通终端 A 保持运行，Ctrl+C 正常结束。

```bash
export QB_HOME="$PWD/.tools/QA 发布"
export PATH="$PWD/artifacts/0.4.0/osx-arm64/Queen Bee.app/Contents/MacOS:$PATH"
unset QB_IOS QB_WORKER
QueenBee.Agent --appium --dev --fixture
```

终端 B 在服务就绪后执行。未接手机时 doctor 返回 3，脚本库仍可使用。

```bash
export QB_HOME="$PWD/.tools/QA 发布"
export PATH="$PWD/artifacts/0.4.0/osx-arm64/Queen Bee.app/Contents/MacOS:$PATH"
nx doctor --json
nx devices --json
nx script install samples/PageFlow
nx script install samples/DeviceInfo
nx script list
```

原生 GUI 自动检查使用 QueenBee.Desktop --smoke --start-agent --lab --examples。请使用独立 QB_HOME 并先退出已有服务。可用 QB_SCREENSHOT 指定 PNG 路径。Mac 在所有显示器休眠时曾遇到 Avalonia.Native -6661，唤醒后原生复测成功。无显示器时追加 --headless 可用 Skia 验证布局和服务启动，不能验证原生窗口或托盘。

## 分组、模板和批量挂载

![macOS 原生分组窗口读取已保存的模板，无手机连接](docs/evidence/r4/configuration.png)

1. 在主窗口选择已安装脚本，在右侧表单中填写非敏感参数。打开左侧“分组与批量挂载…”。没有手机时也可输入模板名并存为新模板。模板与单机覆盖按脚本包摘要隔离。
2. 多选真实设备并保存为分组。组成员来自本机已经登记的设备，单组最多 100 台。主窗口可按组筛选。选择保存的分组预览时会保留离线成员并列出原因。
3. 选择模板。可以指定一台设备写入当前表单值作为覆盖，或清除该覆盖。参数优先级由低到高为脚本默认值、模板、单机覆盖、本次表单。主窗口的多选运行入口会勾选本次表单，使用已存覆盖前请取消勾选。单机直接运行仍提交右侧表单。
4. 刷新预览，检查逐设备生效值、参数来源和阻塞原因。默认要求全部就绪。勾选“仅挂载就绪设备”可跳过受阻设备。“忙时排队”允许已有任务的设备排队，受队列容量和独占会话限制。
5. 预览有效 60 秒，仅可确认一次。“仅保存挂载”不启动任务。选择运行时先保存，再逐台提交并分别检查任务结果。配置变动、连接变化、急停等可能使预览失效。保存挂载的事务不保证多台手机同步或全部执行成功。

### CLI 示例

在 0.4.0 Agent 运行期间执行。用 nx script list 获取摘要，用 nx devices 获取已登记设备的 16 位 ID。以下是针对测试脚本 PageFlow 的示例。参数文件采用 UTF-8 JSON 对象，例如 `{"maxPages":5}`。请勿使用真实账户或凭据。Windows 使用 .\nx.exe 并可使用 --params-file 避免命令行引号问题。

```bash
nx template save --digest SHA256 --name 翻页检查 --params-file params.json
nx template list --digest SHA256
nx group save --name 测试组 --devices ID1,ID2
nx group list
nx override save --digest SHA256 --device ID1 --params '{"maxPages":2}'
nx batch preview --digest SHA256 --group 测试组 --template 翻页检查 --policy all
nx batch bind --preview PREVIEW_ID
nx bindings --batch BATCH_ID
nx run --binding BINDING_ID
```

按需替换 --group 测试组 为 --devices ID1,ID2。--policy ready 仅保存预览中就绪的设备。若需排队，在预览和后续 run 两处都加 --enqueue。更新同名配置时显式使用 --replace。移除配置可用 nx group delete --name 测试组、nx template delete --digest SHA256 --name 翻页检查 或 nx override delete --digest SHA256 --device ID1。删除配置不会撤销已提交的任务。nx bindings 显示最近 500 个挂载及其摘要，核对历史时可用 --device 或 --batch。细节见[设计记录](docs/decisions/004-configuration.md)。

## 设备排队和撤销

升级前先退出旧 Agent 和桌面。挂载绑定的脚本版本和参数会被固定。默认“挂载并运行”在设备被占用时直接拒绝。选择“加入设备队列”会让空闲设备立即运行，忙碌设备按提交顺序等待。每台设备最多等待 8 项，默认 120 秒。CLI 允许设置 1 到 600 秒。这是本地等待时间，运行本身仍有单独的超时。

```bash
nx run --binding BINDING_ID --enqueue --wait-seconds 120
nx queue --device DEVICE_ID
nx report --device DEVICE_ID
nx dequeue --run QUEUED_RUN_ID
```

- QUEUED 只表示入队。等待项没有租约，真正执行时沿用同一 runId 并获得新代次。超过期限为 EXPIRED。
- 在任务记录中选择等待项，点击“撤销排队”仅移除该项。撤销时如已开始，命令会拒绝。请重新核对状态。
- **停止正在执行的任务也会撤销这台设备的后续等待项。** 暂停不会延长排队期限。失败、断线或结果不明时禁止自动续跑。
- nx halt 在本机锁定调度、撤销等待项并请求停止当前运行。检查 pending 和 nx report，待执行结果不明的动作需人工确认。nx reset 只解除本机锁定。重启不会补跑遗留任务。

## 数据库和日志

0.4.0 第一次打开已有 v1 或 v2 库时，会先在 QB_HOME 创建对应版本的备份并校验，再迁移到 v3。旧版无法直接使用升级后的数据库。请保留原始文件和备份。工具菜单支持“只读检查数据库或备份…”，或在发布目录中使用下列命令。Windows 使用 .\\QueenBee.Agent.exe。

```bash
./QueenBee.Agent --inspect-db
./QueenBee.Agent --inspect-db "/path/to/queenbee.db.v2.id.bak"
```

只读检查不迁移、不替换数据库，报告结构版本、完整性和待确认动作计数。失败时先停机并保留主库及其 WAL 文件，人工核对状态后再决定恢复。只读 SQLite 打开 WAL 数据库时可能生成共享内存辅助文件。IPC 诊断写入 QB_HOME/logs，按 UTC 日期和 1 MiB 轮转，暂未自动清理。详见[调度与恢复说明](docs/decisions/003-scheduling.md)。

## 从源码构建

- 构建需 Node 24.24.0、npm 10+ 及 .NET SDK 10.0.404 锁在 global.json，运行时 10.0.15。Mac 先 source tools/env.sh。工具目录存在时优先用项目本地 SDK 与 Node，不改系统默认版本。
- npm ci --prefix tools/ios --no-audit --no-fund 按锁文件还原 Appium 4.1.0、XCUITest 13.11.2、RemoteXPC 6.2.12、WDA 17.6.0。WDA 源码版本不表示已在手机安装。
- ./build.sh 发布 osx-arm64 和 DMG。./build.sh win-x64 在 Mac 交叉发布 Windows ZIP。./build.ps1 在 Windows 发布。两端均为自包含目录，保留 Desktop、Agent、Runtime.Worker、nx 四个入口。
- 从 bin/Release/net10.0 直接调试 Agent 时，把 QB_WORKER 指到 Runtime.Worker 对应输出的完整可执行文件路径。发布目录中这两个程序位于同一层，无需设置。

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet test -c Release --no-build
node tests/pageflow.test.cjs
node --test tests/usb.test.mjs
# 当前平台发布完成后，使用独立临时目录验收版本并存与卸载
node tests/portable.test.mjs
# 生成 Windows ZIP 后校验其文件与架构
python3 tests/audit-zip.py artifacts/0.4.0/QueenBee-win-x64-dev.zip
# 原始 Python 验证需要 Python 3.10+ 和 jsonschema 4.x
.tools/py/bin/python tests/verify.py
# 仅限 Xcode，生成两个不带签名的开发制品
tools/ios/build-unsigned.sh
```

## 独立脚本

脚本清单与参数采用 contracts 和 samples 里的 JSON Schema。SDK 类型在 sdk/queenbee.d.ts。入口为 function step(event,state,parameters)。当前 Agent 支持 device.info、ui.read(page)、ui.tap(nextPage)、ui.wait(page)、timer。timer 完成后回传 result。其余意图拒绝。每个 Worker 单独持有引擎，父进程按运行实例保存状态、冻结参数和最多 8 个意图。暂停发生在动作边界，停止会取消并回收子进程。尚未向脚本发送所有生命周期回调。

```bash
nx script pack samples/PageFlow --out flow.nxscript
nx script validate flow.nxscript --dev
nx script install flow.nxscript
nx script list
nx bind --device DEVICE_ID --digest SHA256 --params '{"maxPages":4}'
nx run --binding BINDING_ID
nx report
nx pause --run RUN_ID
nx resume --run RUN_ID
nx stop --run RUN_ID
nx script uninstall --digest SHA256
```

使用实际返回的标识替换大写占位符。Windows 复杂参数建议用 tools/verify.mjs 避免 PowerShell 引号差异。退出码 0 表示请求成功，2 表示用法或输入校验错误，3 表示环境或通信阻塞，4 表示拒绝或执行异常。run 的 0 仅代表已受理。检查 report 里的 stage、action、evidence 与 reason。CONFIRMED 只证明本测试应用的页码断言或带证据的人工核对。halt 本机锁定跨重启保留，所有任务排空后才能 reset。

生产式校验默认拒绝未签名包。签名者使用外部托管的 P-256 密钥，提前将审核后的公钥放入 QB_HOME/trust/发布者ID.pem。运行 nx script pack DIR --out release.nxscript --key PRIVATE_PEM --publisher ID，再用 nx script validate release.nxscript 校验。撤下信任公钥可阻止新运行。签名输入为排序后的 checksums.json 原始字节，SHA-256、ECDSA P-256、IEEE P1363。更换版本需递增版本号，增加权限需显式 --approve-permissions。选已安装旧版本重新挂载可回退代码。运行中版本不可卸载。保留历史摘要及挂载。只用已审查脚本，Jint 与进程分离不提供操作系统沙箱。

默认 Observe。--dev 仅用于隔离环境中的开发样例，--fixture 仅放开自有测试应用的下一页动作和测试核对。请勿输入密码、令牌、验证码或真实账户资料。QB_HOME 默认是当前用户 LocalApplicationData/QueenBee，包含 SQLite 与本地信任配置。客户端只用当前用户管道。未开放远程控制。

## 工程导览

| 位置 | 内容 |
|---|---|
| QueenBee.slnx、src/QueenBee.* | 共 12 个产品工程，含独立驱动接口、Windows/Mac 平台适配、核心、存储和四个可执行入口 |
| tests/QueenBee.Tests | 第 13 个工程。xUnit、Jint 子进程、SQLite、模拟 W3C 集成 |
| samples/Fixture、PageFlow、DeviceInfo | Xcode 真机应用、读写脚本与第二个只读脚本 |
| contracts、storage、sdk | 原始 Schema、SQL 基线、增量迁移、类型提示 |
| tools、packaging、.github/workflows | USB 与隧道、硬件验证、签名准备、双平台发布与 CI |
| docs/decisions、docs/evidence | 架构、取舍、实测日志与校验值 |
| artifacts | 本地发布目录、开发包、未签名 iOS 制品与独立脚本包 |

原始工作区的 admin、api、terminal agent 目录未改动。压缩包解出的原始 Kit 独立保留，项目根目录的样例及契约由它复制而来。
