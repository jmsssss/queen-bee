# NavaX Device Automation · Codex 开工包

本包是工程任务书、契约草案和可测试样例，不含已编译的桌面程序。放在目标仓库的独立子目录即可，无需覆盖原仓库文件。先阅读同目录的 NavaX_Device_Automation_Codex.md。

## 可直接发给 Codex

> 请先定位并通读 NavaX_Device_Automation_Codex.md 和同目录的 README、契约及样例。在当前仓库直接实施 P0 和 P1，已有部分先验收再补齐。Windows x64 与 macOS Apple Silicon 均须具备本地 USB 真机执行能力，保持独立脚本包和驱动抽象。把 tests 下的离线样例移植为 .NET、Jint 与 SQLite 回归测试，不能以 Node 验证代替 Jint。先解决 Windows 真机接入风险，同时完成可独立验证的工程模块。运行构建、测试、修复并更新 docs/PROGRESS.md。缺少真机、Mac、签名或某平台运行环境时，保留未验证状态并交付验证工具。禁止对真实交易账户执行测试。首轮结束按主文档验收矩阵报告结果。

## 离线检查

在此目录执行。Python 3.10+ 需要安装 jsonschema 4.x，Node 使用 24 LTS。无联网请求，无需 iPhone，不会启动 Appium。

~~~sh
python3 tests/verify.py
node tests/pageflow.test.cjs
~~~

Windows 可将 python3 替换为 py -3。SQL 是本地存储关键约束示例，不是完整迁移。示例脚本是源码、没有生产签名，只面向虚构测试应用 io.navax.fixture。样例中的 page、nextPage 需由 P1 的 iOS 测试应用实现。

## 文件分工

- contracts 包含清单与运行控制消息的 JSON Schema，以及测试样例。
- samples/PageFlow 展示加载脚本、独立参数、等待结果和不确定状态。
- storage 包含最低限度的 SQLite 数据约束和初始索引。
- tests 是契约和状态机的离线验证，宿主还需覆盖权限、隔离、签名、超时与调度。
- docs 包含实际离线检查输出和用于 Codex 接续工作的进度模板。
- docs/ACCEPTANCE.csv 和 docs/COMPATIBILITY.csv 分别记录两端验收结果和真机环境。每次实测后填写证据位置。命令样例仅供结构校验，执行测试时重新生成标识和有效时间。
