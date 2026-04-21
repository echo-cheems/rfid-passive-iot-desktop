# RFID Linux 2

基于 .NET 的无源 RFID 标签检测桌面应用，当前主界面使用 Avalonia，核心逻辑位于独立的 `RFID.Core` 类库中。项目用于连接 RFID 读写器与 GPS 数据源，执行标签盘存，并在桌面端实时展示 EPC、RSSI、经纬度与统计信息。

## 项目结构

```text
.
|-- RFID.Avalonia/   Avalonia 桌面端入口，当前推荐使用
|-- RFID.Core/       RFID 与 GPS 采集、解析、状态管理逻辑
|-- RFID_EXE.sln     解决方案文件
|-- RFID_EXE.csproj  早期 WPF 入口，当前主要作为历史兼容保留
|-- RFID_ch.py       可能用于协议或调试的 Python 脚本
|-- 说明.txt         原始项目备注
```

## 功能概览

- 连接/断开 RFID 设备
- 开始/停止标签盘存
- 读取标签 EPC 与 RSSI
- 通过串口读取 GPS 并显示经纬度
- 展示标签列表、计数与状态栏信息
- 提供基础的读写器参数设置入口

## 技术栈

- .NET 7
- Avalonia UI 11
- .NET 6 类库 (`RFID.Core`)
- `System.IO.Ports`

## 运行要求

- Windows 或 Linux
- .NET SDK 7.0 及以上
- 可访问的 RFID 设备 TCP 服务
- 可访问的 GPS 串口设备

默认参数在 [`RFID.Core/RfidViewModel.cs`](RFID.Core/RfidViewModel.cs) 中定义：

- GPS 串口：`COM3`
- GPS 波特率：`9600`
- RFID 服务地址：`192.168.1.100:8080`
- Linux 下启动窗口时会将 GPS 串口切换为 `/dev/ttyUSB0`

## 快速开始

```bash
dotnet restore RFID_EXE.sln
dotnet build RFID_EXE.sln
dotnet run --project RFID.Avalonia/RFID.Avalonia.csproj
```

## 开发说明

- 推荐以 `RFID.Avalonia` 作为主程序入口继续开发。
- `RFID_EXE.csproj` 对应的是较早的 WPF 版本入口；如果后续不再需要 Windows 专用界面，可以考虑单独移除。
- 当前功率设置命令仅对部分预置功率值做了确认映射，更多协议值需要结合设备指令样本补全。

## 后续建议

- 将设备连接参数迁移到配置文件，而不是硬编码在 ViewModel 中
- 为 RFID 协议解析增加单元测试
- 将 `说明.txt` 中的设备参数说明整理进 `docs/` 目录
- 明确保留还是移除旧的 WPF 入口，避免双入口长期共存
