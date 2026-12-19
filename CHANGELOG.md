# Changelog

## 0.1.0（versionCode 1，未发布）

- 引擎源自 [AetherN2System](https://github.com/AetherKiri/AetherN2System) 的 `2e6c3d4`，现以独立源码分叉维护，存档备份改动已并入源码。
- 统一运行库、配置与存档命名。配置为 `n2system.json`，存档优先写入 `savedata/N2System/<profile-id>/`。静态图像解码和缩略图写入不再依赖旧程序集许可。
- 新增 Android 11+ ARM64 外置宿主，接入标准启动协议 v1。TYN 主 App 尚未注册该引擎。
- 新增 NativeAOT 构建、JNI 帧显示、横屏沉浸模式、触摸、返回键、方向键和手柄按键映射、后台暂停及恢复。
- 覆盖存档前保留一份通过身份和内容校验的旧档，清理再次启动时遗留的脚本临时目录。
- 提供启动协议测试、引擎单测、归档冒烟及 APK 构建检查。尚未做本宿主的设备验证。
