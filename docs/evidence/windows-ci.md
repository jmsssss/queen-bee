# Windows x64 原生 CI 记录

2026-12-22，GitHub Actions 运行器 windows-2022。以下内容摘要自对应任务日志，真实 iPhone 验收独立记录。

| 版本 | 结果 |
|---|---|
| [首次导入 f8a8ff2](https://github.com/jmsssss/queen-bee/actions/runs/51056089001/job/157640166686) | 编译成功，.NET 测试 62/66。急停撤销计数和停止原因各失败 1 项，SQLite 迁移备份句柄未关闭导致 2 项清理失败 |
| [修复后 80d7b51](https://github.com/jmsssss/queen-bee/actions/runs/51056766678/job/157642500074) | Windows 作业成功。Release 编译 0 警告、0 错误，.NET 通过 66/66，跳过 0。PageFlow、USB 辅助单元、离线回放、动态脚本及模板检查通过。桌面自动启动、配置窗口截图及退出通过 |

[Windows 制品 QueenBee-windows-2022](https://github.com/jmsssss/queen-bee/actions/runs/51056766678/artifacts/17546351689) 包含开发版便携 ZIP、Inno Setup 安装程序及校验文件、两张截图。GitHub 记录的外层制品大小为 265997661 字节，SHA-256 为 `3aebf360b10b786bb669e69e36428a5e576c9ce5737b144713c55ef88e51dce0`。下载需要登录 GitHub。制品有保留期限，失效后按 [Windows 交接](../WINDOWS.md) 重新构建。未执行安装器安装或卸载，CI 未连接 iPhone。该结果不证明 USB、WDA、签名、断线恢复或多真机已验收。

本次发现同一 PageFlow 目录按平台独立执行 pack 时，.NET 写入的 ZIP 创建系统字段不同。把 Mac 样例副本的该字段在内存中从 3 改为 0 后，整包 SHA-256 与 Windows 日志完全一致。源代码和校验逻辑未改。跨主机测试应将同一个打包好的 .nxscript 文件分发至两端，避免同一版本在两端重新打包时发生摘要冲突。不要手工改写已安装的包或更改历史摘要。
