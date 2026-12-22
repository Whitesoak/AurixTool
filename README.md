# Aurix Workbench

适用于 Windows 的 AURIX 桌面工具，支持程序烧录、ELF 调试、内存查看和文件转换。

[下载最新版本 AurixTool.zip](https://github.com/Whitesoak/AurixTool/releases/latest/download/AurixTool.zip) · [版本记录](https://github.com/Whitesoak/AurixTool/releases) · [使用说明](WORKBENCH.md)

## 安装与升级

需要 Windows 和 .NET Framework 4.8。将 ZIP 解压到可写目录后运行 AurixTool.exe。已有用户请先结束调试和烧录，关闭软件，再解压到原目录覆盖同名文件。保留 tools 目录及设置文件。

启动后在后台访问 GitHub 的最新正式版接口。左下角显示当前版本号。仅当发现含有效更新包的新正式版时显示红色 NEW。点击 NEW，选择 Close and update 后，程序将正常关闭、下载更新包、核对 GitHub 提供的 SHA-256 和程序版本，再替换主程序并重启。检查失败或没有新版时不提示。自动更新只替换 AurixTool.exe，保留现有配置、工具和日志。

公开 ZIP 仅含桌面程序、配置和图标。使用说明中的完整安装包另含外部依赖。使用相应功能需要另行准备 DAS、AURIXFlasher、ControlCAN 驱动及辅助程序、转换器或 TriCore 工具链。烧录前请核对目标芯片、存储布局及引导程序协议。

## 从源码打包

在 Windows PowerShell 中运行 `.\Build.ps1 -Portable`，生成 `dist\AurixTool.zip`。完整构建和安装包脚本还需要本地 third_party 文件和 AURIX_FLASHER_HOME 指定的工具目录。

维护者发布时递增 `src/Core.cs` 中的 ReleaseVersion（例如 3.1.1），在 main 分支提交改动。使用 GitHub CLI 登录后执行 `.\Publish.ps1`，脚本会推送提交并发布同版本的正式版和 ZIP。
