# Cookbook

按「我要做什么」找做法。每一页都是一个小问题的最短可复制写法；完整示例在
[GitHub 的 samples](https://github.com/lesliebeijing/Arazor/tree/main/samples)。

## 文件、设置与平台

- [选择和保存文件](/cookbook/files)：`StorageProvider`、读写流，不假设本地路径。
- [保存设置](/cookbook/settings)：JSON 源生成、应用数据目录、加载失败回默认。
- [剪贴板](/cookbook/clipboard)：读写文本，并处理没有剪贴板的平台。

## 界面与交互

- [表单校验与异步提交](/cookbook/forms)：`ValidationField`、`AsyncCommand`、`Toast`。
- [切换亮暗主题](/cookbook/theme)：`@theme` 变量与 `Application.RequestedThemeVariant`。
- [虚拟列表：筛选与行留存](/cookbook/lists)：`@template`、`@key`、`MaxKeptRows`。
- [对话框与确认](/cookbook/dialogs)：`Dialog.Confirm` / `Prompt` / 自己的弹窗。
- [快捷键与右键菜单](/cookbook/shortcuts)：`[Shortcut]`、`<ContextMenu>`。

## 测试

- [给窗口写 headless 测试](/cookbook/testing)：`Arazor.Testing`、查找控件、点击、等待。
