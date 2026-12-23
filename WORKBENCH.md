<!-- lang:en -->
# Aurix Workbench

WPF desktop UI. The left rail opens Program, Convert, Debug, and Settings.

## Install

For devices within the same licensed organization, `AurixWorkbench-Setup.exe` includes AURIXFlasher 3.0.16, but no DAS installer. Setup searches for an existing DAS installation. If it is not found, enter or browse to the installed DAS folder before installing. The selected path is saved in Settings. Setup checks for .NET Framework 4.8 before copying files; if it is missing, it downloads and starts Microsoft's installer. This requires Internet access and Windows administrator approval. Restart Windows and rerun Setup if prompted.

## Program

- **Erase:** choose PFlash0, DFlash0, or Erase All. Bank erase checks the TC36x sector map; Erase All uses the flasher's full-Flash mode. CPU0 remains halted.
- **Single Program:** browse or drop one application ELF, then Program.
- **Boot + App:** browse or drop separate Boot and App ELFs; they are programmed in order.
- **CAN Program:** Connect USB-CAN at the top of the tab. USB-CAN Settings selects the ZLG VCI device type, index, channel and bitrate (default: VCI_USBCAN2(II+), index 0, CAN0, 500 kbps). Select a raw application BIN to preview the 1 KiB blocks and CAN frames, then Program BIN. The blue bar shows completed blocks; CAN TRANSFER and Console show Tx/Rx traffic. This uses the BCMU1 bootloader handshake, application erase, transfer with CRC, and finish reply. BIN byte 0 maps to `0xA000C000`; the target must run its matching CAN bootloader. Full traffic is saved to `%LOCALAPPDATA%\AurixTool\logs\can-program-*.log`. The setup bundles the 32-bit ControlCAN helper and libraries; the Windows ZLG USB driver still needs to be installed.
- Programming and erasing require a final confirmation. Logs are in `%LOCALAPPDATA%\AurixTool\logs`.

## Convert

Browse or drop a TriCore ELF; the output directory defaults to that ELF's folder. Convert creates a `.bin`, a cleaned `.hex`, and a report. Its default base is `0xA000C000`; see `tools\AurixElf2Bin\AurixElf2Bin.ini` for the image window and fill byte.

## Debug

Use **Import** to load the ELF built for the firmware currently on the board. The ELF is remembered until changed. The PROJECT tree follows the ELF source folder; right-click to import or remove another source project when needed. Open `.c` and `.h` files in source tabs. Click the gutter or press F9 on a mapped executable line to toggle a breakpoint.

Set **Entry** to `main`, another ELF function, or a `0x` address. Start resets the MCU and runs to Entry. Continue, Pause, Step Into, Step Over, Step Return, and Instruction Step act on CPU0. A blue pointer marks the halted source line. Adding or removing a breakpoint while running briefly pauses CPU0, updates hardware breakpoints, and resumes. Closing Debug clears its breakpoints and disconnects, preserving the CPU's running or halted state. Source stepping requires DWARF line information. Hardware breakpoint capacity is limited by the target.

Import shows the current stage and estimated progress while resolving symbols, line information, flash sections and source paths. A moving bar indicates that objdump is still decoding the line table.

**Arrange views.** Drag a view tab to another group's center to merge it, or to an edge to split the area. The blue preview shows the drop location. Drag along a tab strip to reorder tabs, including source files. Drag dividers to resize and double-click a tab to maximize or restore it. Debug saves the layout on close. Use **Window** to find a view or **View → Reset Layout** to return to the default arrangement.

**Navigate.** Alt+Left / Alt+Right go back and forward. The crosshair jumps to the paused instruction. Double-click a breakpoint or a mapped function in Outline to open its source. F5 continues, F10 steps over, F11 steps in and Shift+F11 steps out. **IgrISR** lets Step Into and Step Over run detected interrupt handlers to their return address. Interrupts still execute.

**Inspect.** Variables lists ELF variables with fixed addresses. Select a variable and click Read while paused, or double-click to watch it in Expressions. Registers shows PC and the CPU0 data and address registers. SFR shows selected system registers exposed by the debug driver. Disassembly decodes a snapshot of 32 bytes at the paused PC. Console supports copying, clearing and automatic scrolling.

Flash / RAM shows the PFlash0 bank address and DFlash0 when present in the ELF. Write Flash uses the 2.7 backup, sector-preservation, mapping check, and readback flow; Reset & Run starts the target afterward. Expressions accepts ELF symbols and members plus `+ - * /` and parentheses. Search the box above the expression list by variable name, member name, or full member path; press Enter or double-click a result to add it. Use the circular arrow to refresh, + to insert an inline expression after the selected variable, × to remove it, and the trash icon to clear all. Press Enter or Tab, or click away, to apply; Esc cancels. Structs and arrays can be expanded; Address and Type appear beside Value. Ctrl + mouse wheel scrolls horizontally. The Console is at the bottom.

**Write Boot → App Flag** writes the TC36x startup marker at `0xAF000000` using a full DFlash backup and readback check. It skips writing if the marker already matches and does not reset the MCU.

### Search source

Press **Ctrl+F** or choose **View → Search** to search the current source file. Select text first to search it immediately with **Ctrl+F**; selected text is treated literally. Check **Global** to search every open PROJECT folder; **Ctrl+Shift+F** opens Global directly. Results show the file path in Global mode and always show line, column, and code preview. Matches are highlighted in results and visible source lines. Double-click a result to open the file and select its full identifier, including underscores. Double-click an identifier in the editor to select it. **File → Open Project** adds a folder; **File → Close Project** closes the selected folder from the PROJECT tree without deleting its files.

Search is literal by default: type `/`, `*`, `"`, or `“` directly. **Match case** distinguishes uppercase from lowercase. With **Regex** checked, escape special regex characters: `\*` searches for `*`, `\.` for `.`, and `\?` for `?`; `/` and quotes are still typed directly. `\s` matches whitespace and `.*` matches any text. Search checks one line at a time and lists up to 2,000 matches.

The source editor uses VS Code Dark+ style C/C++ colors for macros, types, functions, variables, keywords, strings, numbers, and comments.

## Connect and Settings

The bottom-left button changes from blue **Connect** to red **Disconnect**. A connection result appears in a large centered bubble for 0.5 seconds, then fades out over 1.5 seconds. Failures show a reason and write `connectionlost-*.log`. Settings contains the DAS port, Flasher and DAS paths, startup flag option, reset-after-program option, and this guide. Browse selects a file; Auto Find searches installed components. **Search services** lists local DAS services and their detected system/device/core counts; it selects a service with a core when one is found. The saved service name is used on future connections even if the list order changes. Use the port-index row to revert to manual index selection.

If Connect fails, run `tools\ConnectionSmoke.exe` from the installed folder in PowerShell. It uses the saved DAS path and index, lists detected DAS servers, and reports system/device/core counts without halting or resetting the MCU. Compare with the installed DAS `clients\mcd_basic_client.exe`: its Core Select dialog should list CPU0. The connection trace is also saved in `%LOCALAPPDATA%\AurixTool\logs\connectionlost-*.log`.

`tools\ConnectionSmoke.exe --scan` prints all local DAS services as JSON with their detected counts, without running or resetting the MCU.

<!-- lang:zh -->
# Aurix Workbench

左侧图标依次打开 Program、Convert、Debug 和 Settings。

## 安装

`AurixWorkbench-Setup.exe` 内含 AURIXFlasher 3.0.16，但不包含 DAS 安装程序。安装时会查找已有 DAS；未找到时需填写或选择已安装 DAS 的文件夹，路径会保存到 Settings。安装器会检查 .NET Framework 4.8；缺少时从微软下载并启动安装，需要联网及管理员批准。如提示重启，请重启后再运行安装器。

## 烧录

- Erase 可选择 PFlash0、DFlash0 或 Erase All。Erase All 会擦除全部 Flash。
- Single Program 选择或拖入应用 ELF 后刷写。
- Boot + App 分别选择 Boot 和 App ELF，按顺序刷写。
- CAN Program 页顶部连接 USB-CAN；USB-CAN Settings 可设置 ZLG VCI 设备类型、索引、通道、波特率，默认 VCI_USBCAN2(II+)、索引 0、CAN0、500 kbps。导入应用 BIN 后左侧预览分包和 CAN 帧，刷写时蓝色进度条显示已完成块数，右侧和 Console 显示收发信息，完整记录在 `%LOCALAPPDATA%\AurixTool\logs\can-program-*.log`。该功能沿用 BCMU1 Bootloader 的握手、擦除、1 KiB 传输、CRC、结束确认；BIN 第 0 字节映射到 `0xA000C000`。板端需运行匹配的 CAN Bootloader。安装包包含 32 位 ControlCAN 文件，Windows 仍需安装 ZLG USB 驱动。
- 擦除和刷写前需要确认；日志位于 `%LOCALAPPDATA%\AurixTool\logs`。

## 转换

选择或拖入 TriCore ELF。输出目录默认是 ELF 所在目录，生成 BIN、HEX 和报告。默认基址为 `0xA000C000`；转换范围和填充值见 `tools\AurixElf2Bin\AurixElf2Bin.ini`。

## 调试

先用 Import 导入与板上程序一致的 ELF。PROJECT 树显示源码文件，打开 `.c` 或 `.h` 会生成页签。在源码行号旁点击或按 F9 可设置断点。Entry 默认为 `main`，也可填写函数名或 `0x` 地址。Start 从入口启动；Continue、Pause 和步进按钮控制 CPU0。暂停时蓝色指针标记当前位置。

导入时会显示 ELF 解析阶段及估算进度。等待 objdump 解码行号表时显示循环进度条。解析失败后可以重新导入。

**调整布局**　拖动视图标签到另一组中央即可合并，拖到边缘可上下或左右分屏。蓝色区域预览停靠位置。沿标签栏拖动可调整顺序，源码标签也可排序。拖动分隔条调整大小，双击标签放大或还原。关闭 Debug 时自动保存布局。通过 **Window** 找到各个视图，点击 **View → Reset Layout** 恢复默认布局。

**导航与步进**　Alt+左 / 右方向键后退和前进，准星按钮返回当前暂停位置。双击 Breakpoints 的断点或 Outline 中的函数跳转到源码。F5 继续，F10 步过，F11 步入，Shift+F11 返回。勾选 **IgrISR** 后，步入和步过遇到已识别的中断时会尝试运行到中断返回地址，中断仍会执行。

**查看数据**　Variables 列出 ELF 中有固定地址的变量，暂停时选中后点 Read 读取，双击加入 Expressions。Registers 显示 CPU0 的 PC、数据和地址寄存器。SFR 显示驱动提供的部分 CPU 系统寄存器。Disassembly 显示暂停位置起始 32 字节的反汇编。Console 支持复制、清空和自动滚动。Flash / RAM 默认在右下方。

Expressions 支持 ELF 变量、结构体成员与 `+ - * /` 运算；上方搜索框可按变量名、成员名或完整成员路径查找，按 Enter 或双击结果即可添加。点击 + 也可添加，输入后按 Enter、Tab 或点击框外提交。× 删除选中项，垃圾桶图标清空。Ctrl + 滚轮横向滚动。下方是 Console。

**Write Boot → App Flag** 快捷写入 `0xAF000000` 的 TC36x 启动标识；先备份 DFlash，写后回读校验。标识已正确时跳过写入，不自动复位。

### 搜索源码

按 **Ctrl+F** 或选择 **View → Search** 搜索当前源码；先选中文字再按 **Ctrl+F** 会立即按原文搜索。勾选 **Global** 搜索 PROJECT 中所有已打开的工程，**Ctrl+Shift+F** 可直接打开全局搜索。结果包含行号、列号和代码预览；全局搜索还显示完整文件路径。搜索结果和源码中可见的匹配内容会高亮。双击结果会打开文件并选中完整标识符（包括下划线）；在源码中双击也会选中完整标识符。**File → Open Project** 添加工程目录，**File → Close Project** 关闭 PROJECT 中选中的工程，不删除磁盘文件。

默认按普通文字搜索，`/`、`*`、`"`、`“` 直接输入。**Match case** 区分大小写。勾选 **Regex** 后，搜索星号用 `\*`，句点用 `\.`，问号用 `\?`；斜杠和引号仍直接输入。`\s` 匹配空白字符，`.*` 匹配任意文字。每次按行搜索，最多显示 2,000 个结果。

源码编辑区采用 VS Code Dark+ 风格的 C/C++ 配色，区分宏、类型、函数、变量、关键字、字符串、数字和注释。

## 连接与设置

左下角 Connect 连接，连接后变为 Disconnect。结果气泡显示 0.5 秒，再用 1.5 秒渐隐。失败原因会显示在气泡并记录到 `connectionlost-*.log`。Settings 可设置 DAS 端口、Flasher 和 DAS 路径；Browse 选择文件，Auto Find 查找安装组件。Search services 会列出 DAS 服务及各自发现的系统、设备和内核数；找到内核时自动选择对应服务，之后按服务名称连接，不受列表序号变化影响。需要手动指定索引时选择“Use DAS port index”。Help 可切换中文和英文。

连接失败时，可在安装目录用 PowerShell 运行 `tools\ConnectionSmoke.exe`。它读取保存的 DAS 路径和设备索引，列出服务器、系统、芯片和内核数量，不会暂停或复位 MCU。也可打开 DAS 自带的 `clients\mcd_basic_client.exe`，确认 Core Select 是否列出 CPU0。分阶段日志会保存在 `%LOCALAPPDATA%\AurixTool\logs\connectionlost-*.log`。

`tools\ConnectionSmoke.exe --scan` 可输出本机各 DAS 服务的探测结果，不会运行或复位 MCU。
