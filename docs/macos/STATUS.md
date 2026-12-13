# macOS 状态与验证范围

macOS **1.2.0**（构建号 **54**）适用于 Apple Silicon，最低系统版本为 macOS 15。[下载与校验](https://github.com/Noredge/JavMetaLite/releases/tag/macos-v1.2.0) · [变更记录](../../CHANGELOG.md#macos-120) · [界面截图](../SCREENSHOTS.md#macos-120) · [发布检查清单](RELEASE-CHECKLIST.md)

[Windows 正式版](https://github.com/Noredge/JavMetaLite/releases/latest) 保持 GitHub Latest。

GitHub 包采用 **ad-hoc 签名**，不提供 Developer ID 或公证。项目的 `github-adhoc` 政策允许正式发布，但不代表 Apple 身份验证、恶意软件扫描或 Gatekeeper 自动放行。首次打开方式见 [安装说明](../../macos/README.md#first-launch)。

## 1.2.0 发布验证

- [标签提交 1231380](https://github.com/Noredge/JavMetaLite/commit/1231380305020b17e9b32643bfed88b0250229e2) 的 [Mac 全量检查与打包](https://github.com/Noredge/JavMetaLite/actions/runs/49171658549) 和 [Windows 回归与便携包验证](https://github.com/Noredge/JavMetaLite/actions/runs/49171636430) 均通过。
- 在 Apple Silicon Mac（macOS 27.2.1）解压并启动标签构建的应用，核对签名、随包 Worker 版本及源码清单。在原生窗口中导入临时影片、编辑标题、展开预览后取消，视频和 NFO 的哈希均未变化。再次预览并保存后，NFO 更新了标题并补齐 Jellyfin 番号标识，视频和其他字段保持不变。随包 Worker 的 10 项测试覆盖空标题、同名海报替换、取消和恢复归档。
- 正式 ZIP、校验文件和清单均已从公开地址重新下载并与构建产物逐字节核对。应用使用 ad-hoc 签名。此次测试通过命令行启动，未覆盖首次浏览器下载后的手动放行。ZIP 的 SHA-256 为 `a21052f6ae5b954a21855c4cb6ae3fd05a8c70fdaf6425c3c5eb1fc52174f256`。

[1.1.0 验证记录](https://github.com/Noredge/JavMetaLite/blob/macos-v1.1.0/docs/macos/STATUS.md) · [1.0 验证记录](https://github.com/Noredge/JavMetaLite/blob/macos-v1.0.1/docs/macos/STATUS.md)

## 使用与恢复边界

- 保存默认先预览；过期 revision/plan、外部文件变化与输入冲突必须拒绝。取消/失败保留草稿和可恢复现场，不自动重放保存。
- 事务恢复核验文件后，只有符合已记录状态且未变化的记录才可由用户确认归档。归档只移动日志；相关影片须重新导入取得新基线。参考 JSON 不含可执行计划，也不自动恢复草稿。
- 旧预览版日志缺少可信前后态证据，保持只读。按 [人工核查流程](TESTING.md#legacy-transaction-records)保留原日志、核对文件与备份后处理，不能通过删除警告宣称已恢复。
- 队列和未提交草稿不会在普通退出后自动恢复。1.2.0 可从选图窗口将本地图片移到废纸篓，移除前会单独确认文件路径。1.1.0 请使用 Finder。

## 尚未覆盖

- Intel、最低 macOS 15 实机、干净 Mac、完整 Xcode 宿主/UI 构建及完整 OS/硬件矩阵。
- 物理外接卷、SMB、物理拔盘、断电和保存中途真实崩溃；磁盘映像测试不能外推为这些结果。
- 全部次级窗口、物理中日输入法、完整 VoiceOver、手势、多显示器及慢/大图片的全部组合。
- 小时/天级原生压力、真实大型媒体库、完整来源图片与验证码/登录流程、Jellyfin 扫描。
- Developer ID、公证和自动 Gatekeeper 接受未建立；若选择更严格分发政策，必须另行验证。首次下载/手动放行仅按最终 Release 的实测记录说明。

开发过程与旧版本数据保留在 Git 历史。维护命令见 [TESTING](TESTING.md)，分发规则见 [RELEASING](RELEASING.md)。
