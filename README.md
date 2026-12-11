<p align="center">
  <img src="assets/logo.png" width="76" alt="ValorantStretch Logo">
</p>

<p align="center">
  <img src="assets/readme-hero.svg" width="100%" alt="VALORANT 4:3 一键真实拉伸">
</p>

<p align="center">
  <a href="https://github.com/chongchonghaoman/ValorantStretch/releases/latest"><img alt="下载最新版" src="https://img.shields.io/badge/下载-最新版-ff4655?style=for-the-badge"></a>
  <img alt="Windows" src="https://img.shields.io/badge/Windows-10%20%2F%2011-101a26?style=for-the-badge&logo=windows11">
  <img alt="NVIDIA" src="https://img.shields.io/badge/GPU-NVIDIA-76b900?style=for-the-badge&logo=nvidia">
  <a href="LICENSE"><img alt="MIT License" src="https://img.shields.io/badge/License-MIT-f5f2ed?style=for-the-badge"></a>
</p>

> [!IMPORTANT]
> 仅支持 Windows + NVIDIA 显卡。第一次使用需要完成 Monitor 禁用、NVIDIA 全屏 GPU 缩放和自定义分辨率设置。

## START // 首次准备

1. 下载并打开最新版 EXE。
2. 点击 **首次初始化 / NVIDIA**。
3. 按助手禁用当前 **Monitor 设备**，不要禁用 NVIDIA 显卡。
4. 在 NVIDIA 控制面板创建 `1280×882` 和你的目标 4:3 分辨率。
5. 设置 **全屏缩放 → GPU → 覆盖游戏和程序的缩放模式**。
6. 游戏关闭时，点击 **一次性准备游戏**。

首次准备完成后，不需要每次重复设置。

## RUN // 日常使用

1. 打开工具，选择目标分辨率和延迟时间，推荐 `8–10 秒`。
2. 点击 **启动自动拉伸监听**。
3. 从 WeGame / Riot Client 正常启动游戏。

工具会自动完成：

`1280×882 启动桥接 → 目标 4:3 拉伸 → 退出游戏恢复桌面`

## RECOVERY // 恢复

- 主界面点击 **恢复桌面**。
- 或随时按下 `Ctrl + Alt + R`。
- 如需彻底撤销，在 **首次初始化 / NVIDIA** 中重新启用 Monitor。

## REQUIREMENTS // 运行要求

- Windows 10 / 11
- NVIDIA 显卡
- 已安装 VALORANT / 无畏契约
- NVIDIA 控制面板中已保存 `1280×882` 与目标分辨率

## SOURCE // 源码构建

使用 Windows PowerShell：

```powershell
./build.ps1
```

生成文件位于 `dist/ValorantStretch.exe`，构建后会自动运行只读自检。

## NOTICE // 声明

本仓库基于 chongchonghaoman 的 [ValorantStretch v1.15.2](https://github.com/chongchonghaoman/ValorantStretch/tree/4d45edaeb46a1d96ae86ae1ae30988cfd177a3e0)，保留上游提交历史和 [MIT 许可证](LICENSE)。页首下载入口指向上游发布页，本仓库的修改可按上文步骤从源码构建。

本项目与 Riot Games、腾讯游戏无隶属或合作关系。使用第三方工具产生的风险由使用者自行承担。

<p align="center">
  <strong>OPEN SOURCE // MIT LICENSE</strong>
</p>
