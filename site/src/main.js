import { html } from '@purityjs/core/jit';
import { mount, state, compute, each, when, onMount, onDispose, watch } from '@purityjs/core';
import {
  STATUSES,
  AREAS,
  validateReport,
  filterFeatures,
  featureSearchText,
  safeUrl,
  parseRoute,
  routeHash,
  pageSlice,
  formatPct,
  csv,
} from './model.ts';
import {
  readLocale,
  saveLocale,
  statusLabels,
  productStatusLabels,
  areaLabels,
  exclusionLabels,
} from './localisation.ts';
import './style.css';

const REPO_BLOB = 'https://github.com/KoalaFacts/FactsPDF/blob/main/';
let unmountApp;

async function boot() {
  const app = document.querySelector('#app');
  const language = readLocale();
  const msg = (zh, en) => (language === 'zh' ? zh : en);
  document.documentElement.lang = language === 'zh' ? 'zh-CN' : 'en';
  app.replaceChildren(
    Object.assign(document.createElement('p'), {
      textContent: msg('正在加载实测兼容性报告…', 'Loading measured compatibility report…'),
      className: 'boot-message',
    }),
  );
  try {
    const response = await fetch(`${import.meta.env.BASE_URL}data/report.json`);
    if (!response.ok) throw new Error(`HTTP ${response.status}`);
    const data = validateReport(await response.json());
    app.replaceChildren();
    ({ unmount: unmountApp } = mount(() => Tracker(data), app));
  } catch (error) {
    app.replaceChildren();
    const box = document.createElement('section');
    box.className = 'load-error';
    box.setAttribute('role', 'alert');
    const h = document.createElement('h1');
    h.textContent = msg('无法加载实测兼容性报告', 'Unable to load compatibility report');
    const p = document.createElement('p');
    p.textContent =
      msg('未显示缓存或估算的支持状态。', 'No cached or estimated support status is displayed. ') +
      String(error.message);
    const button = document.createElement('button');
    button.textContent = msg('重试', 'Retry');
    button.addEventListener('click', boot);
    box.append(h, p, button);
    app.append(box);
  }
}

function Tracker(data) {
  const locale = state(readLocale());
  const route = state(parseRoute(location.hash, data));
  const toast = state('');
  let previousFocus = null;
  let timer;

  const t = (zh, en) => (locale() === 'zh' ? zh : en);
  const sLabel = (status) => statusLabels[locale()][status] || status;
  const aLabel = (area) => areaLabels[locale()][area] || area;
  const pLabel = (status) => productStatusLabels[locale()][status] || status;
  const eLabel = (reason) => exclusionLabels[locale()][reason] || reason;

  const searchRows = data.features.map((f) => ({ ...f, _search: featureSearchText(f) }));
  const filtered = compute(() => filterFeatures(searchRows, route()));
  const pagination = compute(() => pageSlice(filtered(), route().page));
  const selected = compute(() => data.features.find((f) => f.id === route().feature) || null);
  const summary = data.summary;

  function change(patch, reset = true) {
    route({ ...route.peek(), ...(reset ? { page: 1 } : {}), ...patch });
  }
  function clear() {
    route({ q: '', section: 'features', area: 'all', status: 'all', feature: '', page: 1 });
  }
  function notice(message) {
    toast(message);
    clearTimeout(timer);
    timer = setTimeout(() => toast(''), 3500);
  }
  function close() {
    if (history.state?.factsPdfDetail) history.back();
    else change({ feature: '' }, false);
    previousFocus?.focus();
  }
  function open(id, event) {
    previousFocus = event?.currentTarget || document.activeElement;
    const next = { ...route.peek(), feature: id };
    const url = location.pathname + location.search + routeHash(next);
    if (url !== location.pathname + location.search + location.hash) {
      if (route.peek().feature) history.replaceState(history.state, '', url);
      else history.pushState({ factsPdfDetail: true }, '', url);
    }
    route(next);
  }
  function exportCsv() {
    const url = URL.createObjectURL(new Blob([csv(filtered())], { type: 'text/csv;charset=utf-8' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = `FactsPDF-${String(data.commit).slice(0, 8)}-report.csv`;
    a.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  }
  const featureUrl = () => location.origin + location.pathname + routeHash(route());
  async function copy() {
    try {
      await navigator.clipboard.writeText(featureUrl());
      notice(t('链接已复制', 'Link copied'));
    } catch {
      notice(t('无法访问剪贴板，请复制下方链接', 'Clipboard unavailable; copy the link below'));
    }
  }

  onMount(() => {
    const dialog = document.querySelector('#feature-dialog');
    watch(() => {
      const current = route();
      const url = location.pathname + location.search + routeHash(current);
      if (url !== location.pathname + location.search + location.hash) {
        history.replaceState(history.state, '', url);
      }
      queueMicrotask(() => {
        if (current.feature && !dialog.open) {
          dialog.showModal();
          dialog.querySelector('.close')?.focus();
        } else if (!current.feature && dialog.open) {
          dialog.close();
        }
      });
    });
    watch(() => {
      document.documentElement.lang = locale() === 'zh' ? 'zh-CN' : 'en';
      saveLocale(locale());
    });
    const update = () => route(parseRoute(location.hash, data));
    const key = (e) => {
      if (e.key === '/' && !['INPUT', 'TEXTAREA', 'SELECT'].includes(e.target.tagName) && !dialog.open) {
        e.preventDefault();
        document.querySelector('#query')?.focus();
      }
    };
    window.addEventListener('hashchange', update);
    window.addEventListener('keydown', key);
    onDispose(() => {
      window.removeEventListener('hashchange', update);
      window.removeEventListener('keydown', key);
      clearTimeout(timer);
    });
  });

  function badge(f) {
    return html`<span class=${'badge ' + f.status}>${() => `${sLabel(f.status)} · ${formatPct(f.passRate)}`}</span>`;
  }

  function renderPageList(d) {
    const chromeTotal = d.pages?.chrome ?? 0;
    const factspdfTotal = d.pages?.factspdf ?? 0;
    const maxPages = Math.max(chromeTotal, factspdfTotal);
    if (!maxPages) {
      return html`<p class="differ-note">${() => t('差异页面图像仅在 main 分支 CI 构建中附带。', 'Rendered comparison PNGs are attached on main CI builds.')}</p>`;
    }
    const indices = Array.from({ length: Math.min(maxPages, 4) }, (_, idx) => idx + 1);
    const side = (label, engine, n, total) =>
      n <= total
        ? html`<figure><figcaption>${label}</figcaption><img loading="lazy" alt=${`${engine} ${d.case} page ${n}`} src=${`${import.meta.env.BASE_URL}differs/${d.key}/${engine}-${n}.png`} /></figure>`
        : html`<figure class="missing-page"><figcaption>${label}</figcaption><p class="differ-note">${() => t(`未生成第 ${n} 页（共 ${total} 页）`, `No page ${n} rendered (${total} total)`)}</p></figure>`;
    return html`<div class="differ-images">
      ${chromeTotal !== factspdfTotal ? html`<p class="differ-note">${() => t(`页数不一致：FactsPDF ${factspdfTotal} 页 vs Chromium ${chromeTotal} 页`, `Page count differs: FactsPDF ${factspdfTotal} vs Chromium ${chromeTotal}`)}</p>` : null}
      ${indices.map(
        (n) => html`<div class="differ-pair">
          ${side(`${t('FactsPDF 第', 'FactsPDF page ')}${n}`, 'factspdf', n, factspdfTotal)}
          ${side(`${t('Chromium 第', 'Chromium page ')}${n}`, 'chrome', n, chromeTotal)}
        </div>`,
      )}
    </div>`;
  }

  function detail(f) {
    return html`
      <header class="detail-head">
        <div>
          <span class="eyebrow">${() => aLabel(f.area)} · <code>${f.id}</code></span>
          <h2 id="detail-title">${f.name}</h2>
          ${badge(f)}
        </div>
        <button class="close" aria-label=${() => t('关闭详情 / Close details', 'Close details')} @click=${close}>×</button>
      </header>
      <div class="detail-body">
        <dl class="detail-grid">
          <div><dt>${() => t('通过率（非无效应项按候选语法等权平均）', 'Measured pass rate (mean over alternatives)')}</dt><dd class="mono">${formatPct(f.passRate)}</dd></div>
          <div><dt>${() => t('Chromium CSS.supports / 可解析', 'Chromium accepted')}</dt><dd>${() => (f.supported ? t('是', 'Yes') : t('否', 'No'))}</dd></div>
          <div><dt>${() => t('有效语法用例 / 总计', 'Counted grammar cases / total')}</dt><dd class="mono">${`${f.sameCounted} / ${f.countedCases} (${f.totalCases} total)`}</dd></div>
          <div><dt>${() => t('无效应 / 忽略 / 阻塞 / WPT', 'Inert / Ignored / Blocked / WPT')}</dt><dd class="mono">${`inert ${f.inertCount} · ignored ${f.ignoredCount} · blocked ${f.blockedCount} · WPT ${f.wpt.same}/${f.wpt.total}`}</dd></div>
        </dl>
        ${f.legacyAliasOf ? html`<p class="alias-note">${() => t('旧别名对应规范属性：', 'Legacy alias of: ')}<code>${f.legacyAliasOf}</code></p>` : null}
        ${f.notGeneratedReasons.length ? html`<div class="limitation"><h3>${() => t('未展开语法（阻止 full 状态）', 'Unexpanded grammar (blocks full)')}</h3><p>${f.notGeneratedReasons.join('; ')}</p></div>` : null}
        ${f.blockedBy.length ? html`<p class="blocked-note">${() => t('控制页阻塞原因：', 'Blocked causes: ')}${f.blockedBy.map((b) => `${b.cause} (${b.count})`).join(', ')}</p>` : null}
        <section class="detail-section">
          <h3>${() => t('语法分支明细（generic 作为 1 个分支权重计入）', 'Grammar alternatives (generic weighs as one alternative)')}</h3>
          <div class="mini-table-wrap"><table class="mini-table">
            <thead><tr><th>${() => t('分支', 'Alternative')}</th><th>${() => t('支持', 'Supported')}</th><th>${() => t('有效通过', 'Same / Counted')}</th><th>${() => t('无效应', 'Inert')}</th><th>${() => t('通过率', 'Rate')}</th></tr></thead>
            <tbody>${f.alternatives.map(
              (a) => html`<tr>
                <td><code>${a.id}</code>${a.generic ? html` <small>${() => t('(通用值)', '(generic)')}</small>` : null}</td>
                <td>${a.supported ? '✓' : '—'}</td>
                <td class="mono">${`${a.same} / ${a.counted}`}</td>
                <td class="mono">${a.inert}</td>
                <td class="mono">${formatPct(a.passRate)}</td>
              </tr>`,
            )}</tbody>
          </table></div>
        </section>
        ${f.refusals.length ? html`<section class="detail-section"><h3>${() => t('引擎显式拒绝汇总', 'Engine refusals')}</h3><ul class="detail-list">${f.refusals.map(
          (r) => html`<li><code>${r.code}</code> (${r.count}) — ${r.message} <small>${r.samples.join(', ')}</small></li>`,
        )}</ul></section>` : null}
        ${f.differs.length ? html`<section class="detail-section"><h3>${() => `${t('静默视觉差异', 'Silent differences')} (${f.differsTotal})`}</h3>${f.differs.map(
          (d) => html`<div class="differ-card">
            <div class="differ-title"><code>${d.case}</code>${d.ignored ? html` <span class="tag">${() => t('忽略声明', 'ignored')}</span>` : null}${d.inert ? html` <span class="tag">${() => t('无效应', 'inert')}</span>` : null}${d.blocked ? html` <span class="tag">${d.blocked}</span>` : null}</div>
            ${renderPageList(d)}
          </div>`,
        )}</section>` : null}
        ${f.wpt.total > 0 ? html`<section class="evidence"><h3>${() => `WPT (${f.wpt.same} / ${f.wpt.total} ${t('同', 'same')}, ${f.wpt.nonInertSame} / ${f.wpt.nonInert} ${t('非无效应', 'non-inert')})`}</h3>
          ${f.wpt.failedSamples.length ? html`<ul class="detail-list">${f.wpt.failedSamples.map(
            (w) => html`<li><a href=${safeUrl(w.url)} target="_blank" rel="noopener noreferrer">${w.relPath} ↗</a> — <code>${w.outcome}${w.code ? ` ${w.code}` : ''}</code></li>`,
          )}</ul>` : html`<p>${() => t('关联 WPT 测试全部通过。', 'All attached WPT tests passed.')}</p>`}
        </section>` : null}
        <div class="share"><button @click=${copy}>${() => t('复制此项链接', 'Copy feature link')}</button><input aria-label="Feature link" readonly .value=${featureUrl} /></div>
      </div>`;
  }

  return html`
    <a class="skip-link" href="#results" @click=${(e) => { e.preventDefault(); document.querySelector('#results')?.focus(); }}>${() => t('跳到结果', 'Skip to results')}</a>
    <header class="topbar">
      <a class="brand" href=${import.meta.env.BASE_URL}><span class="mark">F</span><span>FactsPDF <small>COMPATIBILITY</small></span></a>
      <nav>
        <span class="early">${() => t('容器实测 · 非手工清单', 'Measured in container · not manual claims')}</span>
        <button class="language" @click=${() => locale(locale() === 'zh' ? 'en' : 'zh')}>${() => (locale() === 'zh' ? 'English' : '中文')}</button>
        <a class="repo" href="https://github.com/KoalaFacts/FactsPDF" target="_blank" rel="noopener noreferrer">GitHub ↗</a>
      </nav>
    </header>
    <div class="page-shell">
      <section class="hero">
        <div>
          <div class="eyebrow">HTML · CSS · WPT · CONTAINER BASELINE</div>
          <h1>Can I Render</h1>
          <p>${() => t('由参考 Chromium 容器针对 @webref/css 语法套件与 Web Platform Tests 自动实测计算，不含人工手写状态。', 'Computed directly from container-rendered @webref/css grammar suites and Web Platform Tests against Chromium. Zero hand-written claims.')}</p>
        </div>
        <div class="snapshot">
          <label>${() => t('实测数据版本', 'Measured baseline')}</label>
          <div class="snapshot-meta"><span>report v${data.schemaVersion}</span> · <span class="mono">WPT ${data.summary.wpt.commit.slice(0, 8)}</span></div>
          <a href=${`https://github.com/KoalaFacts/FactsPDF/commit/${String(data.commit)}`} target="_blank" rel="noopener noreferrer"><span class="mono">${String(data.commit).slice(0, 8)}</span> · Chromium ${data.environment.grammar.chromium} ↗</a>
        </div>
      </section>

      <section class="metrics-strip" aria-label="Measured compatibility overview">
        <div class="metric-card primary">
          <span class="metric-label">${() => t('实测兼容总分', 'Measured score')}</span>
          <strong class="metric-value" data-score>${formatPct(summary.score)}</strong>
          <small>${() => t(`按 ${summary.featuresInScore} 个在 Chromium 中有打印效应的特性平均；${summary.featuresNoEffect} 个无打印效应项不计入分母`, `Mean over ${summary.featuresInScore} features with a Chromium printed effect; ${summary.featuresNoEffect} with no printed effect excluded`)}</small>
        </div>
        <div class="metric-card">
          <span class="metric-label">${() => t('已验证特性', 'Features verified')}</span>
          <strong class="metric-value" data-total>${summary.featuresVerified} / ${summary.featuresInScore}</strong>
          <small>${() => `${summary.featuresUnverified} ${t('项未验证计 0 分', 'unverified (score 0)')} · ${summary.featuresTotal} ${t('项标准特性总计', 'features total')}`}</small>
        </div>
        <div class="metric-card">
          <span class="metric-label">${() => t('静默差异 (differs)', 'Silent differences')}</span>
          <strong class="metric-value">${summary.silentDifferences.grammar + summary.silentDifferences.wpt}</strong>
          <small>${() => `${t('语法', 'Grammar')} ${summary.silentDifferences.grammar} (${summary.silentDifferences.grammarIgnored} ignored) · WPT ${summary.silentDifferences.wpt}`}</small>
        </div>
        <div class="metric-card">
          <span class="metric-label">${() => t('WPT 实测（独立统计）', 'WPT standalone')}</span>
          <strong class="metric-value">${formatPct(summary.wpt.passRate)}</strong>
          <small>${() => `${summary.wpt.nonInertSame}/${summary.wpt.nonInertTotal} ${t('非无效应', 'non-inert')} · ${formatPct(summary.wpt.shareRun)} ${t('已运行', 'of WPT run')} (${summary.wpt.imported}/${summary.wpt.discovered})`}</small>
        </div>
      </section>

      <section class="statbar" aria-label="Measured status counts">
        <div class="stat total"><span class="stat-num" data-feature-count>${summary.featuresTotal}</span><span>${() => t('全部特性', 'Total features')}</span></div>
        ${STATUSES.map(
          (s) => html`<button class=${() => `stat ${s} ${route().status === s ? 'active' : ''}`} aria-pressed=${() => (route().status === s ? 'true' : 'false')} @click=${() => change({ section: 'features', status: route.peek().status === s ? 'all' : s })}><span class="stat-num">${summary.statusCounts[s]}</span><span><i class=${'dot ' + s}></i>${() => sLabel(s)}</span></button>`,
        )}
      </section>

      <div class="sections" role="tablist" aria-label="Report sections">
        <button role="tab" aria-selected=${() => (route().section === 'features' ? 'true' : 'false')} class=${() => `sec-tab ${route().section === 'features' ? 'selected' : ''}`} @click=${() => change({ section: 'features' })}>${() => `${t('标准特性', 'Features')} (${summary.featuresTotal})`}</button>
        <button role="tab" aria-selected=${() => (route().section === 'wpt' ? 'true' : 'false')} class=${() => `sec-tab ${route().section === 'wpt' ? 'selected' : ''}`} @click=${() => change({ section: 'wpt' })}>${() => `WPT ${t('规范集', 'Specs')} (${data.wptSpecs.length})`}</button>
        <button role="tab" aria-selected=${() => (route().section === 'product' ? 'true' : 'false')} class=${() => `sec-tab ${route().section === 'product' ? 'selected' : ''}`} @click=${() => change({ section: 'product' })}>${() => `${t('产品能力', 'Product')} (${data.product.length})`}</button>
        <button role="tab" aria-selected=${() => (route().section === 'project' ? 'true' : 'false')} class=${() => `sec-tab ${route().section === 'project' ? 'selected' : ''}`} @click=${() => change({ section: 'project' })}>${() => `${t('项目用例', 'Project cases')} (${data.projectCases.cases})`}</button>
      </div>

      ${when(
        () => route().section === 'features',
        () => html`<div class="workspace">
          <aside class="sidebar">
            <h2>${() => t('按标准区域浏览', 'Browse by area')}</h2>
            <button class=${() => (route().area === 'all' ? 'category selected' : 'category')} @click=${() => change({ area: 'all' })}><span>${() => t('全部区域', 'All areas')}</span><b>${summary.featuresTotal}</b></button>
            ${AREAS.map(
              (area) => html`<button class=${() => (route().area === area ? 'category selected' : 'category')} @click=${() => change({ area })}><span>${() => aLabel(area)}</span><b>${summary.areas[area] ?? 0}</b></button>`,
            )}
            <section class="scope-note">
              <h3>${() => t('评分规则', 'Scoring rules')}</h3>
              <p>${() => t('WPT 不计入总分均值，仅用于校验 full 状态与打印效应', 'WPT is kept separate from score; it only blocks full and confirms effect')}</p>
              <p>${() => t('所有 generic 关键字与 CSS 数学函数仅作 1 个分支权重', 'Generic values (var, calc, inherit) weigh as a single alternative')}</p>
              <p>${() => t('无效应 / 被跳过用例不虚增通过率，未展开语法计 0 分', 'Inert cases never inflate pass rate; unverified features score 0')}</p>
            </section>
          </aside>
          <main id="results" tabindex="-1">
            <div class="searchbox"><span aria-hidden="true">⌕</span><input id="query" type="search" role="searchbox" aria-label="Search compatibility" placeholder=${() => t('搜索属性、元素、错误码（如 FPDF1202）或差异原因…', 'Search properties, elements, diagnostic codes (e.g. FPDF1202) or limits…')} .value=${() => route().q} @input=${(e) => change({ q: e.target.value })} /><kbd>/</kbd></div>
            <div class="toolbar">
              <label><span>${() => t('区域', 'Area')}</span><select aria-label=${() => t('区域筛选', 'Area filter')} .value=${() => route().area} @change=${(e) => change({ area: e.target.value })}><option value="all">${() => t('全部区域', 'All areas')}</option>${AREAS.map((area) => html`<option value=${area}>${() => aLabel(area)}</option>`)}</select></label>
              <label><span>${() => t('支持状态', 'Status')}</span><select aria-label=${() => t('支持状态筛选', 'Support status filter')} .value=${() => route().status} @change=${(e) => change({ status: e.target.value })}><option value="all">${() => t('全部状态', 'All statuses')}</option>${STATUSES.map((s) => html`<option value=${s}>${() => sLabel(s)}</option>`)}</select></label>
              <button class="reset" @click=${clear}>${() => t('清除筛选', 'Clear filters')}</button>
            </div>
            <div class="download-row">
              <a class="download-link" href=${`${import.meta.env.BASE_URL}data/report.json`} download="FactsPDF-report.json">${() => t('下载实测报告 JSON (v2)', 'Download measured report JSON (v2)')} ↓</a>
              <span class="format-notice">${() => t('注意：JSON 已切换为基于容器基线计算的 v2 格式（替代原手工 v1 快照）。', 'Note: Downloadable JSON format changed from hand-written v1 to computed report v2.')}</span>
            </div>
            <div class="results-heading"><h2>${() => (route().area === 'all' ? t('全部特性', 'All features') : aLabel(route().area))} <span>${() => filtered().length}</span></h2><button class="export" @click=${exportCsv}>${() => t('导出筛选结果 CSV', 'Export filtered CSV')} ↓</button></div>
            <div class="table-wrap"><table><caption class="visually-hidden">FactsPDF measured compatibility report</caption><thead><tr><th>${() => t('特性', 'Feature')}</th><th>${() => t('实测结果', 'Result')}</th><th>${() => t('拒绝 / 差异明细', 'Refusals & differences')}</th><th>WPT</th></tr></thead><tbody>
              ${each(
                () => pagination().items,
                (item) => html`<tr>
                  <td><button class="feature-button" @click=${(e) => open(item().id, e)}>${() => item().name}</button><small>${() => aLabel(item().area)}</small>${item().legacyAliasOf ? html`<small class="alias-chip">${() => `alias -> ${item().legacyAliasOf}`}</small>` : null}</td>
                  <td><span class=${() => `badge ${item().status}`}>${() => `${sLabel(item().status)} · ${formatPct(item().passRate)}`}</span></td>
                  <td>
                    <div class="failure-lines">
                      ${item().refusals.slice(0, 2).map((r) => html`<p class="scope"><code>refused ${r.code}</code> · ${r.samples.slice(0, 4).join(', ')} (${r.count})</p>`)}
                      ${item().differsTotal > 0 ? html`<p class="limits"><code>differs</code> (${item().differsTotal}) <button class="inline-view" @click=${(e) => open(item().id, e)}>[${() => t('查看', 'view')}]</button></p>` : null}
                      ${item().notGeneratedReasons.length ? html`<p class="limits"><code>notGenerated</code> · ${item().notGeneratedReasons[0]}</p>` : null}
                      ${!item().refusals.length && !item().differsTotal && !item().notGeneratedReasons.length ? html`<p class="scope">${() => (item().status === 'no-effect' ? t('Chromium 控制页对比无可见差异，不计入总分。', 'Inert or unsupported in Chromium; excluded from score.') : t('已测语法用例全部通过。', 'All tested grammar cases passed.'))}</p>` : null}
                    </div>
                    <p class="limits mono">${`counted ${item().countedCases} · inert ${item().inertCount} · blocked ${item().blockedCount}${item().blockedBy.length ? ` (by ${item().blockedBy[0].cause})` : ''}`}</p>
                  </td>
                  <td><span class="milestone">${() => (item().wpt.total ? `${item().wpt.same} / ${item().wpt.total}` : '—')}</span><small>${() => (item().wpt.total ? `non-inert ${item().wpt.nonInertSame}/${item().wpt.nonInert}` : t('无 WPT 关联', 'No WPT links'))}</small></td>
                </tr>`,
                (item) => item.id,
              )}
            </tbody></table></div>
            ${when(() => filtered().length === 0, () => html`<section class="empty" data-testid="empty"><h3>${() => t('没有匹配特性', 'No matching features')}</h3><p>${() => t('未匹配到特性或错误码，请调整筛选条件。', 'No features match the active filters.')}</p><button @click=${clear}>${() => t('清除筛选', 'Clear filters')}</button></section>`)}
            <div class="pagination"><span aria-live="polite">${() => `${t('第', 'Page')} ${pagination().page} / ${pagination().totalPages} · ${filtered().length} ${t('项特性', 'features')}`}</span><div><button ?disabled=${() => pagination().page <= 1} aria-label=${() => t('上一页', 'Previous page')} @click=${() => change({ page: pagination().page - 1 }, false)}>← ${() => t('上一页', 'Previous')}</button><button ?disabled=${() => pagination().page >= pagination().totalPages} aria-label=${() => t('下一页', 'Next page')} @click=${() => change({ page: pagination().page + 1 }, false)}>${() => t('下一页', 'Next')} →</button></div></div>
          </main>
        </div>`,
      )}

      ${when(
        () => route().section === 'wpt',
        () => html`<section class="panel-section" aria-label="WPT specification breakdown">
          <div class="panel-head">
            <div>
              <h2>${() => t('Web Platform Tests 分规范统计（独立于语法总分）', 'Web Platform Tests by specification (separate from score)')}</h2>
              <p>${() => `${t('固定 WPT 提交', 'Pinned WPT commit')} ${summary.wpt.commit.slice(0, 10)}: ${summary.wpt.discovered} ${t('发现', 'discovered')} -> ${summary.wpt.imported} ${t('实测运行', 'imported & run')} (${formatPct(summary.wpt.shareRun)}), ${summary.wpt.nonInertSame}/${summary.wpt.nonInertTotal} ${t('非无效应通过', 'non-inert same')} (${formatPct(summary.wpt.passRate)})`}</p>
            </div>
            <a class="download-link" href=${`${import.meta.env.BASE_URL}data/report.json`} download="FactsPDF-report.json">${() => t('下载实测报告 JSON (v2)', 'Download measured report JSON (v2)')} ↓</a>
          </div>
          <div class="exclusion-grid">${Object.entries(summary.wpt.excluded).map(
            ([reason, count]) => html`<div class="excl-pill"><span>${() => eLabel(reason)}</span><b>${count}</b></div>`,
          )}</div>
          <div class="data-table-wrap"><table class="data-table">
            <thead><tr><th>${() => t('WPT 规范目录', 'WPT spec')}</th><th>${() => t('总数', 'Total')}</th><th>Reftest / Print / Visual</th><th>${() => t('非无效应通过', 'Non-inert Same')}</th><th>${() => t('通过率', 'Pass rate')}</th><th>Refused / Differs / Inert</th></tr></thead>
            <tbody>${data.wptSpecs.map(
              (spec) => html`<tr>
                <td class="mono">${spec.spec}</td>
                <td class="mono">${spec.total}</td>
                <td class="mono">${`${spec.reftest} / ${spec.printReftest} / ${spec.visual}`}</td>
                <td class="mono">${`${spec.nonInertSame} / ${spec.nonInertTotal}`}</td>
                <td class="mono">${formatPct(spec.passRate)}</td>
                <td class="mono">${`${spec.refused} / ${spec.differs} / ${spec.inert}`}</td>
              </tr>`,
            )}</tbody>
          </table></div>
        </section>`,
      )}

      ${when(
        () => route().section === 'product',
        () => html`<section class="panel-section" aria-label="Product capabilities">
          <div class="panel-head">
            <div>
              <h2>${() => t('产品与运行时能力（独立于渲染评分）', 'Product & runtime capabilities (outside rendering score)')}</h2>
              <p>${() => t('单页渲染无法判定多平台分发、CLI/API、PDF/A 与合规限制；以下各项均关联仓库中对应验证测试或工作流。', 'Capabilities that cannot be judged from a single rendered page sit outside the score and link directly to proving tests in the repository.')}</p>
            </div>
          </div>
          <div class="data-table-wrap"><table class="data-table">
            <thead><tr><th>ID</th><th>${() => t('分组', 'Group')}</th><th>${() => t('能力名称', 'Capability')}</th><th>${() => t('状态', 'Status')}</th><th>${() => t('验证测试与工作流', 'Proving tests & workflow')}</th></tr></thead>
            <tbody>${data.product.map(
              (p) => html`<tr>
                <td class="mono">${p.id}</td>
                <td>${() => (p.group === 'runtime' ? t('接入与平台', 'Runtime') : 'PDF')}</td>
                <td>${() => (locale() === 'zh' ? p.nameZh : p.name)}</td>
                <td><span class=${'prod-badge ' + p.status}>${() => pLabel(p.status)}</span></td>
                <td>${p.tests.length === 0 && !p.workflow ? '—' : html`<div class="proof-links">${p.tests.map((tp) => html`<a href=${safeUrl(REPO_BLOB + tp)} target="_blank" rel="noopener noreferrer"><code>${tp}</code> ↗</a>`)}${p.workflow ? html`<a href=${safeUrl(REPO_BLOB + p.workflow)} target="_blank" rel="noopener noreferrer"><code>${p.workflow}</code> ↗</a>` : null}</div>`}</td>
              </tr>`,
            )}</tbody>
          </table></div>
        </section>`,
      )}

      ${when(
        () => route().section === 'project',
        () => html`<section class="panel-section" aria-label="Project regression cases">
          <div class="panel-head">
            <div>
              <h2>${() => t('项目自有用例 tests/compat（永不计入兼容评分）', 'Project regression cases in tests/compat (never counted in score)')}</h2>
              <p>${() => t('以下回归与历史缺口用于守住具体缺陷修复，独立于来自 @webref/css 与 WPT 的外部兼容性评分。', 'These curated regression cases guard targeted fixes separately and never enter the @webref/css or WPT compatibility score.')}</p>
            </div>
          </div>
          <div class="metrics-strip">
            <div class="metric-card"><span class="metric-label">${() => t('用例组', 'Case groups')}</span><strong class="metric-value">${data.projectCases.rows}</strong></div>
            <div class="metric-card"><span class="metric-label">${() => t('用例总数（未计分）', 'Cases (uncounted)')}</span><strong class="metric-value">${data.projectCases.cases}</strong></div>
            <div class="metric-card"><span class="metric-label">${() => t('已知收缩缺口清单', 'Shrinking known-gaps')}</span><strong class="metric-value">${data.projectCases.knownGaps}</strong><small><a class="download-link" href=${safeUrl(REPO_BLOB + 'tests/compat/known-gaps.json')} target="_blank" rel="noopener noreferrer">tests/compat/known-gaps.json ↗</a></small></div>
          </div>
        </section>`,
      )}

      <details class="method">
        <summary>${() => t('兼容性总分、WPT 与基线是如何计算的？', 'How is measured support determined?')}</summary>
        <p>${() => t('每个特性以非无效应（Chromium 输出不同于移除声明控制页）用例按语法分支等权计算通过率；所有 generic 值合计作 1 个分支。仅有在 Chromium 中经 CSS.supports() 或控制页差值确认产生打印效应的特性才进入总分分母；WPT 独立统计，仅影响是否可标记为 full。', 'Each feature computes its pass rate across non-inert cases weighted equally by grammar alternative (all generic values combined count as one alternative). Only features accepted by Chromium with at least one non-inert printed effect enter the score; WPT stays outside the score and blocks full on any failure.')}</p>
        <p>${() => data.formatNotice}</p>
        <p class="mono">${`@webref/css ${data.environment.versions.webrefCss ?? ''} · @webref/elements ${data.environment.versions.webrefElements ?? ''} · pdfjs ${data.environment.grammar.pdfjs} · comparator v${data.environment.grammar.comparator}`}</p>
      </details>

      <footer>
        <span>FactsPDF · ${() => t('容器实测工程报告，不作发布承诺', 'Measured container report, not a release claim')}</span>
        <span>Purity.js · npm <code>@purityjs/core</code> · <span class="mono">${__SITE_COMMIT__.slice(0, 8)}</span></span>
      </footer>
    </div>
    <dialog id="feature-dialog" aria-labelledby="detail-title" @cancel=${(e) => { e.preventDefault(); close(); }} @click=${(e) => { if (e.target === e.currentTarget) close(); }}>
      ${each(() => (selected() ? [selected()] : []), (item) => detail(item()), (item) => item.id)}
    </dialog>
    <div class="toast" role="status" aria-live="polite">${() => toast()}</div>
  `;
}

boot();
