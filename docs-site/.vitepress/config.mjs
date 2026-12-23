import { defineConfig } from 'vitepress'

// GitHub Pages serves a project site under /<repository>/; a custom domain serves it at the root.
// The workflow sets DOCS_BASE to "/" once a custom domain is added.
const base = process.env.DOCS_BASE || '/Arazor/'

export default defineConfig({
  lang: 'zh-CN',
  base,
  title: 'Arazor',
  description: '用 Razor 语法写原生桌面 UI：C# · 编译期生成 · NativeAOT 友好',
  cleanUrls: true,
  srcExclude: ['README.md'],
  themeConfig: {
    nav: [
      { text: '指南', link: '/guide/getting-started' },
      { text: '模板', link: '/guide/templates' },
      { text: 'Cookbook', link: '/cookbook/' },
      { text: '参考', link: '/reference/' },
      { text: '示例', link: 'https://github.com/lesliebeijing/Arazor/tree/main/samples' },
      { text: 'GitHub', link: 'https://github.com/lesliebeijing/Arazor' },
    ],
    sidebar: {
      '/guide/': [
        {
          text: '入门',
          items: [
            { text: '快速开始', link: '/guide/getting-started' },
            { text: '模板与项目骨架', link: '/guide/templates' },
          ],
        },
        {
          text: '构建与发布',
          items: [
            { text: 'NativeAOT', link: '/guide/native-aot' },
            { text: '真实窗口的验证', link: '/guide/real-window' },
            { text: '打包', link: '/guide/packaging' },
            { text: '接入自己的项目', link: '/guide/existing-project' },
          ],
        },
        {
          text: '更长的教程',
          items: [
            { text: '完整入门（GitHub）', link: 'https://github.com/lesliebeijing/Arazor/blob/main/getting_started.md' },
          ],
        },
      ],
      '/cookbook/': [
        {
          text: 'Cookbook',
          items: [
            { text: '总览', link: '/cookbook/' },
            { text: '选择和保存文件', link: '/cookbook/files' },
            { text: '保存设置', link: '/cookbook/settings' },
            { text: '剪贴板', link: '/cookbook/clipboard' },
            { text: '表单校验与异步提交', link: '/cookbook/forms' },
            { text: '切换亮暗主题', link: '/cookbook/theme' },
            { text: '虚拟列表：筛选与行留存', link: '/cookbook/lists' },
            { text: '对话框与确认', link: '/cookbook/dialogs' },
            { text: '快捷键与右键菜单', link: '/cookbook/shortcuts' },
            { text: 'headless 测试', link: '/cookbook/testing' },
          ],
        },
      ],
      '/reference/': [
        {
          text: '开始',
          items: [{ text: '参考索引', link: '/reference/' }],
        },
        {
          text: '语言与样式',
          items: [
            { text: '语法与标记', link: '/reference/syntax' },
            { text: '响应式状态、store 与上下文', link: '/reference/reactivity' },
            { text: '列表、虚拟列表与 RowList', link: '/reference/lists' },
            { text: '组件、插槽、模板与泛型', link: '/reference/components' },
            { text: '样式与主题', link: '/reference/styles' },
            { text: '桌面内置套件', link: '/reference/builtin' },
          ],
        },
        {
          text: '工具与项目',
          items: [
            { text: '诊断', link: '/reference/diagnostics' },
            { text: 'IDE 支持', link: '/reference/ide' },
            { text: '热重载', link: '/reference/hot-reload' },
            { text: '架构', link: '/reference/architecture' },
            { text: '三方 UI 库支持', link: '/reference/third-party' },
            { text: '已知限制与路线图', link: '/reference/limitations' },
          ],
        },
        {
          text: '更多',
          items: [
            { text: '更新记录', link: 'https://github.com/lesliebeijing/Arazor/blob/main/docs/whats-new.md' },
          ],
        },
      ],
    },
    search: { provider: 'local' },
    socialLinks: [{ icon: 'github', link: 'https://github.com/lesliebeijing/Arazor' }],
    editLink: {
      pattern: 'https://github.com/lesliebeijing/Arazor/edit/main/docs-site/:path',
      text: '在 GitHub 编辑此页',
    },
    footer: {
      message: '用 Razor 语法写原生桌面 UI',
      copyright: 'Arazor · Apache-2.0',
    },
  },
})
