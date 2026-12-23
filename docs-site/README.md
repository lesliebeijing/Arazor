# Arazor docs site

VitePress 生成的纯静态站点。需要 Node.js 22 或更新版本。

```bash
cd docs-site
npm install
npm run dev
npm run build
```

`npm run build` 的产物在 `.vitepress/dist/`。

默认 `base` 是 `/Arazor/`，对应 GitHub Pages 的项目地址 `https://<user>.github.io/Arazor/`。
以后绑定自定义域名（站点位于根路径）时，在部署时设置 `DOCS_BASE=/`。GitHub 上的
`.github/workflows/docs.yml` 会在 `docs-site/` 变化后构建并部署到 GitHub Pages。

在仓库的 Settings → Pages → Build and deployment 里把 Source 设为 **GitHub Actions**（只需一次）。
