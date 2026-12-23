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
      { text: '参考', link: '/reference/' },
      { text: '示例', link: 'https://github.com/lesliebeijing/Arazor/tree/main/samples' },
      { text: 'GitHub', link: 'https://github.com/lesliebeijing/Arazor' },
    ],
    sidebar: {
      '/guide/': [
        {
          text: '指南',
          items: [
            { text: '快速开始', link: '/guide/getting-started' },
            { text: '完整入门（GitHub）', link: 'https://github.com/lesliebeijing/Arazor/blob/main/getting_started.md' },
          ],
        },
      ],
      '/reference/': [
        {
          text: '参考',
          items: [
            { text: '参考索引', link: '/reference/' },
            { text: '完整语言参考（GitHub）', link: 'https://github.com/lesliebeijing/Arazor/blob/main/README.md' },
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
