import { test, expect } from '@playwright/test';
const base='/FactsPDF/';
test('loads the audited snapshot using local npm-built assets without console failures', async({page})=>{
  const errors=[]; page.on('pageerror',e=>errors.push(e.message));
  await page.goto(base);await expect(page.getByRole('heading',{name:'Can I Render',exact:true})).toBeVisible();
  await expect(page).toHaveTitle('FactsPDF · Can I Render');
  await expect(page.locator('[data-total]')).toHaveText('418');
  await expect(page.getByRole('searchbox')).toBeVisible();
  await expect(page.locator('tbody tr')).toHaveCount(25);
  // The banner displays the current audited engine-source commit. Earlier
  // preformatted and spacing features keep their original historical commits
  // in the model tests; no prior binary is relabelled.
  await expect(page.getByText('60f49a67',{exact:true}).first()).toBeVisible();
  expect(errors).toEqual([]);
});
test('numeric font-weight describes real normal/bold role selection and limits',async({page})=>{
  await page.goto(base+'#q=font-weight');
  await page.getByRole('button',{name:'English',exact:true}).click();
  await page.getByRole('button',{name:'font-weight',exact:true}).click();
  const details=page.getByRole('dialog');
  await expect(details).toBeVisible();
  await expect(details).toContainText('from 1 to 1000');
  await expect(details).toContainText('above 500 selects the bold chain');
  await expect(details).toContainText('FPDF1507');
  await expect(details).toContainText('variable font');
  await expect(details).toContainText('bolder/lighter');
  await expect(details).toContainText('FPDF1202');
  await page.keyboard.press('Escape');
  await expect(details).not.toBeVisible();
});
test('bounded LTR soft-wrap justification is discoverable without claiming full CSS Text',async({page})=>{
  await page.goto(base+'#q=text-align%3Ajustify');
  await page.getByRole('button',{name:'text-align / text-align-last',exact:true}).click();
  const details=page.getByRole('dialog');
  await expect(details).toBeVisible();
  await expect(details).toContainText('PDF TJ');
  await expect(details).toContainText('start/end');
  await expect(details).toContainText('RTL');
  await expect(details).toContainText('text-align-last:auto');
  await page.keyboard.press('Escape');
  await expect(details).not.toBeVisible();
});
test('bounded letter spacing shows real PDF behaviour and strict failure limits',async({page})=>{
  await page.goto(base+'#q=letter-spacing');
  await page.getByRole('button',{name:'letter-spacing',exact:true}).click();
  const details=page.getByRole('dialog');
  await expect(details).toBeVisible();
  await expect(details).toContainText('PDF Tc');
  await expect(details).toContainText('1000pt');
  await expect(details).toContainText('FPDF1202');
  await expect(details).toContainText('kerning');
  await page.keyboard.press('Escape');
  await expect(details).not.toBeVisible();
});
test('word-spacing is discoverable as actual PDF positioning with explicit rejection',async({page})=>{
  await page.goto(base+'#q=word-spacing');
  await page.getByRole('button',{name:'word-spacing',exact:true}).click();
  const details=page.getByRole('dialog');
  await expect(details).toBeVisible();
  await expect(details).toContainText('PDF TJ');
  await expect(details).toContainText('无上限');
  await expect(details).toContainText('FPDF1202');
  await page.keyboard.press('Escape');
  await expect(details).not.toBeVisible();
});
test('border-box report sizing is discoverable with strict boundaries',async({page})=>{
  await page.goto(base+'#q=box-sizing');
  await page.getByRole('button',{name:'box-sizing',exact:true}).click();
  const details=page.getByRole('dialog');
  await expect(details).toBeVisible();
  await expect(details).toContainText('border-box');
  await expect(details).toContainText('FPDF1302');
  await expect(details).toContainText('table');
  await page.keyboard.press('Escape');
  await expect(details).not.toBeVisible();
});
test('computed line-height is discoverable with explicit supported bounds',async({page})=>{
  await page.goto(base+'#q=line-height');
  await page.getByRole('button',{name:'line-height',exact:true}).click();
  const details=page.getByRole('dialog');
  await expect(details).toBeVisible();
  await expect(details).toContainText('150%');
  await expect(details).toContainText('1.5rem');
  await expect(details).toContainText('数学函数');
  await expect(details).toContainText('FPDF1302');
  await page.keyboard.press('Escape');
  await expect(details).not.toBeVisible();
});
test('filters and detail links survive refresh without inventing versions',async({page})=>{
  await page.goto(base);await page.getByRole('searchbox').fill('border-style');
  await page.getByRole('button',{name:'border-style',exact:true}).click();
  await expect(page.getByRole('dialog')).toBeVisible();
  await expect(page.getByRole('dialog').getByText('部分支持',{exact:true})).toBeVisible();
  await expect(page.getByRole('dialog').getByText('M7',{exact:true}).first()).toBeVisible();
  const { readFile } = await import('node:fs/promises');
  const snapshot = JSON.parse(await readFile(new URL('../data/compatibility.json', import.meta.url)));
  const feature = snapshot.features.find(row => row.id === 'css.border-style');
  expect(feature.introduced_release).toBeNull();
  expect(feature.last_audited_commit).toBe('9c72911ab0ee2a49c31a95a2600e0a0e4b142156');
  expect(feature.test_reference).toContain('/blob/9c72911ab0ee2a49c31a95a2600e0a0e4b142156/tests/FactsPDF.Tests/BorderBandTests.cs');
  await expect(page.getByRole('dialog').locator(`a[href="${feature.test_reference}"]`)).toHaveCount(1);
  await page.reload();await expect(page.getByRole('dialog')).toBeVisible();
  await page.keyboard.press('Escape');await expect(page.getByRole('dialog')).not.toBeVisible();
  expect(page.url()).not.toContain('feature=');
});
test('category and status remain independent and empty results are explicit',async({page})=>{
  await page.goto(base+'#category=HTML%E5%85%83%E7%B4%A0&status=unknown');
  await expect(page.getByTestId('empty')).toBeVisible();
  await page.getByRole('button',{name:'清除筛选',exact:true}).first().click();
  await expect(page.locator('tbody tr')).toHaveCount(25);
});
test('literal search cannot execute template HTML or JavaScript',async({page})=>{
  await page.goto(base);await page.getByRole('searchbox').fill('<img src=x onerror=alert(1)>');
  await expect(page.getByTestId('empty')).toBeVisible();
  await expect(page.locator('img')).toHaveCount(0);
});
test('category data, milestone filtering, language and CSV download work',async({page})=>{
  await page.goto(base);await page.getByLabel('类别筛选').selectOption('CSS属性');
  await page.getByLabel('引入阶段筛选').selectOption('M6');
  await expect(page.locator('tbody tr')).toHaveCount(6);
  await page.getByRole('button',{name:'English',exact:true}).click();
  await expect(page.getByRole('searchbox')).toHaveAttribute('placeholder',/Search/);
  const download=page.waitForEvent('download');await page.getByRole('button',{name:'Export filtered CSV ↓',exact:true}).click();
  const saved=await download;
  expect(saved.suggestedFilename()).toMatch(/\.csv$/);
  const {readFile}=await import('node:fs/promises');
  const {csv,filterFeatures}=await import('../src/model.mjs');
  const data=JSON.parse(await readFile(new URL('../data/compatibility.json',import.meta.url)));
  expect(await readFile(await saved.path(),'utf8')).toBe(csv(filterFeatures(data.features,{category:'CSS属性',milestone:'M6'})));
});
test('unknown routes are safe and pagination can go back',async({page})=>{
  await page.goto(base+'#page=10000&feature=not-real');
  await expect(page.getByRole('dialog')).not.toBeVisible();
  await expect(page.locator('tbody tr')).toHaveCount(18);
  await page.getByRole('button',{name:'上一页',exact:true}).click();
  await expect(page.locator('tbody tr')).toHaveCount(25);
});
test('snapshot load failure is visible and retry recovers',async({page})=>{
  await page.route('**/data/compatibility.json',route=>route.fulfill({status:500,body:'error'}));
  await page.goto(base);await expect(page.getByRole('alert')).toContainText('无法加载');
  await page.unroute('**/data/compatibility.json');
  await page.getByRole('button',{name:'重试',exact:true}).click();await expect(page.locator('[data-total]')).toHaveText('418');
});
test('mobile layout contains controls and visible detail without viewport overflow',async({page})=>{
  await page.setViewportSize({width:390,height:844});await page.goto(base+'#q=css.width');
  await expect(page.getByRole('searchbox')).toBeVisible();
  expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth)).toBe(true);
  await page.getByRole('button',{name:'width',exact:true}).click();
  await expect(page.getByRole('dialog')).toBeVisible();
  expect(await page.getByRole('dialog').evaluate(el=>el.getBoundingClientRect().width)).toBeLessThanOrEqual(390);
});
test('keyboard shortcut focuses search and status counts are not completion percentages',async({page})=>{
  await page.goto(base);await expect(page.getByRole('searchbox')).toBeVisible();
  await page.keyboard.press('/');await expect(page.getByRole('searchbox')).toBeFocused();
  await expect(page.getByText(/不是标准覆盖率/)).toBeVisible();
});
test('desktop review capture',async({page})=>{
  await page.setViewportSize({width:1440,height:1024});await page.goto(base+'#category=CSS%E5%B1%9E%E6%80%A7');
  await expect(page.getByRole('button',{name:'width',exact:true})).toBeVisible();
  await page.screenshot({path:'test-results/compatibility-desktop.png',fullPage:true});
  await page.getByRole('button',{name:'width',exact:true}).click();
  await page.screenshot({path:'test-results/compatibility-detail.png'});
});

test('detail Back and Forward restore the filtered list and dialog',async({page})=>{
  await page.goto(base);
  await page.getByRole('searchbox').fill('border-style');
  await page.getByRole('button',{name:'border-style',exact:true}).click();
  await expect(page.getByRole('dialog')).toBeVisible();
  await page.goBack();
  await expect(page.getByRole('dialog')).not.toBeVisible();
  await expect(page.getByRole('searchbox')).toHaveValue('border-style');
  await page.goForward();
  await expect(page.getByRole('dialog')).toBeVisible();
  await expect(page.locator('#detail-title')).toHaveText('border-style');
});

test('mobile source JSON download remains visible and byte-identical',async({page})=>{
  await page.setViewportSize({width:390,height:844});
  await page.goto(base);
  const link=page.getByRole('link',{name:'下载原始 JSON'});
  await expect(link).toBeVisible();
  const pending=page.waitForEvent('download');await link.click();
  const download=await pending;
  expect(download.suggestedFilename()).toBe('FactsPDF-compatibility.json');
  const {readFile}=await import('node:fs/promises');
  expect(await readFile(await download.path())).toEqual(await readFile(new URL('../data/compatibility.json',import.meta.url)));
  await page.screenshot({path:'test-results/compatibility-mobile.png',fullPage:true});
});

for(const closeWith of ['Escape','button','backdrop']){
  test(`closing clicked details with ${closeWith} restores the list entry`,async({page})=>{
    const errors=[];page.on('pageerror',e=>errors.push(e.message));
    page.on('console',m=>{if(m.type()==='error')errors.push(m.text());});
    await page.goto(base);
    await page.getByRole('searchbox').fill('border-style');
    const listUrl=page.url();
    await page.getByRole('button',{name:'border-style',exact:true}).click();
    await expect(page.getByRole('dialog')).toBeVisible();
    const featureUrl=page.url();
    if(closeWith==='Escape')await page.keyboard.press('Escape');
    else if(closeWith==='button')await page.getByRole('button',{name:'关闭详情 / Close details'}).click();
    else await page.mouse.click(2,2);
    await expect(page.getByRole('dialog')).not.toBeVisible();
    await expect(page).toHaveURL(listUrl);
    await page.goForward();
    await expect(page).toHaveURL(featureUrl);
    await expect(page.getByRole('dialog')).toBeVisible();
    await expect(page.locator('#detail-title')).toHaveText('border-style');
    expect(errors).toEqual([]);
  });
}

test('closing a directly loaded detail stays on the lookup page',async({page})=>{
  await page.goto(base+'#feature=css.width');
  await expect(page.getByRole('dialog')).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(page.getByRole('dialog')).not.toBeVisible();
  await expect(page.getByRole('searchbox')).toBeVisible();
  expect(new URL(page.url()).pathname).toBe(base);
  expect(page.url()).not.toContain('feature=');
});

test('English filters expose translated accessible names',async({page})=>{
  await page.goto(base);await page.getByRole('button',{name:'English',exact:true}).click();
  await expect(page.getByRole('heading',{name:'Can I Render',exact:true})).toBeVisible();
  await expect(page).toHaveTitle('FactsPDF · Can I Render');
  for(const name of ['Category filter','Support status filter','Introduction milestone filter']){
    await expect(page.getByRole('combobox',{name,exact:true})).toBeVisible();
  }
});

test('literal all search survives refresh and detail history',async({page})=>{
  await page.goto(base);await page.getByRole('searchbox').fill('all');
  await expect(page).toHaveURL(/#q=all$/);
  const count=await page.locator('.results-heading h2 span').textContent();
  expect(Number(count)).toBeGreaterThan(0);
  await page.reload();await expect(page.getByRole('searchbox')).toHaveValue('all');
  await expect(page.locator('.results-heading h2 span')).toHaveText(count);
  await page.locator('.feature-button').first().click();
  await expect(page.getByRole('dialog')).toBeVisible();
  await page.keyboard.press('Escape');await expect(page.getByRole('dialog')).not.toBeVisible();
  await expect(page.getByRole('searchbox')).toHaveValue('all');
  await expect(page).toHaveURL(/#q=all$/);
});

test('uppercase identifier search works in a Turkish browser context',async({browser})=>{
  const context=await browser.newContext({locale:'tr-TR'});
  try{
    const page=await context.newPage();await page.goto('http://127.0.0.1:4173'+base);
    await page.getByRole('searchbox').fill('CSS.WIDTH');
    await expect(page.getByRole('button',{name:'width',exact:true})).toBeVisible();
  }finally{await context.close();}
});

test('audited PDF text decoration can be searched and its limitations read',async({page})=>{
  await page.goto('/FactsPDF/#q=text-decoration');
  await expect(page.getByRole('button',{name:'text-decoration',exact:true})).toBeVisible();
  await page.getByRole('button',{name:'text-decoration',exact:true}).click();
  await expect(page.getByRole('dialog')).toContainText('line-through');
  await expect(page.getByRole('dialog')).toContainText('overline');
});

test('Unicode report casing shows real render limits and source-linked evidence',async({page})=>{
  await page.goto(base+'#q=text-transform');
  // The persistent test browser locale is Chinese; select the translated
  // English snapshot before opening the modal (which traps outside clicks).
  await page.getByRole('button',{name:'English',exact:true}).click();
  await page.getByRole('button',{name:'text-transform',exact:true}).click();
  const details=page.getByRole('dialog');
  await expect(details).toBeVisible();
  await expect(details).toContainText('Unicode');
  await expect(details).toContainText('FPDF1305');
  await expect(details).toContainText('capitalize');
  await expect(details).toContainText('Final_Sigma');
  await expect(details).toContainText('FPDF1504');
  await page.keyboard.press('Escape');
  await expect(details).not.toBeVisible();
});

test('root-rem report box width and padding details disclose current source boundaries',async({page})=>{
  await page.goto(base+'#feature=css.width');
  const details=page.getByRole('dialog');
  await expect(details).toBeVisible();
  await expect(details).toContainText('rem');
  await expect(details).toContainText('FPDF1302');
  await expect(details).toContainText('col');
  await page.keyboard.press('Escape');
  await page.goto(base+'#feature=css.padding');
  await expect(details).toBeVisible();
  await expect(details).toContainText('rem');
  await expect(details).toContainText('表格');
  await expect(details).toContainText('FPDF1202');
});

test('element em geometry is discoverable without claiming browser CSS sizing',async({page})=>{
  await page.goto(base+'#feature=css.width');
  const details=page.getByRole('dialog');
  await expect(details).toBeVisible();
  await expect(details).toContainText('em');
  await expect(details).toContainText('table');
  await page.keyboard.press('Escape');
  await page.goto(base+'#feature=css.margin');
  await expect(details).toBeVisible();
  await expect(details).toContainText('em');
  await expect(details).toContainText('FPDF1302');
});

test('English lookup describes real bounded PDF list marker support',async({page})=>{
  // The browser suite runs with a Chinese locale; select English *before*
  // opening the details modal, which traps clicks outside the dialog.
  await page.goto(base+'#q=list-style-type');
  await page.getByRole('button',{name:'English',exact:true}).click();
  await page.getByRole('button',{name:'list-style-type',exact:true}).click();
  const details=page.getByRole('dialog');
  await expect(details).toBeVisible();
  await expect(details).toContainText('upper-roman');
  await expect(details).toContainText('hollow-circle');
  await expect(details).toContainText('solid-square');
  await expect(details).toContainText('3999');
  await expect(details).toContainText('FPDF1202');
  await expect(details).toContainText('Actual PDF');
});

test('rounded quote/report cards show real source-painted PDF scope and explicit unsupported values',async({page})=>{
  // The plain border-radius search spans two pages since the border rows name it, so search by the stable ID.
  await page.goto('/FactsPDF/#q=css.border-radius');
  await page.getByRole('button',{name:'English',exact:true}).click();
  await page.getByRole('button',{name:'border-radius',exact:true}).click();
  const detail=page.getByRole('dialog');
  await expect(detail).toContainText('Bezier');
  await expect(detail).toContainText('72pt');
  await expect(detail).toContainText('elliptical');
  await expect(detail).toContainText('one to four physical');
  await expect(detail).toContainText('four independent');
  await expect(detail).toContainText('border-top-left-radius');
  await expect(detail).toContainText('CSS specificity');
  await expect(detail).toContainText('FPDF1201');
  await expect(detail).toContainText('FPDF1401');
});

test('minimum-height business cards show actual PDF scope and limits in English',async({page})=>{
  await page.goto('/FactsPDF/#q=min-height');
  await page.getByRole('button',{name:'English',exact:true}).click();
  await page.getByRole('button',{name:'min-height',exact:true}).click();
  const dialog=page.getByRole('dialog');
  await expect(dialog).toBeVisible();
  await expect(dialog).toContainText('PDF panel backgrounds');
  await expect(dialog).toContainText('border-box');
  await expect(dialog).toContainText('FPDF1302');
  await expect(dialog).toContainText('Not generic CSS Sizing');
  await page.keyboard.press('Escape');
  await expect(dialog).not.toBeVisible();
});


test('English image-height view distinguishes measured physical PDF from general CSS Sizing', async({page})=>{
  await page.goto('/FactsPDF/');
  await page.getByRole('button',{name:'English',exact:true}).click();
  await page.goto('/FactsPDF/#feature=css.height');
  const detail=page.getByRole('dialog');
  await expect(detail).toBeVisible();
  await expect(detail).toContainText('native-aspect width');
  await expect(detail).toContainText('object-fit');
  await expect(detail).toContainText('FPDF1302');
});


test('English bounded image max-height includes real PDF and negative recovery scope', async ({page}) => {
  await page.goto('/FactsPDF/');
  await page.getByRole('button',{name:'English',exact:true}).click();
  await page.goto('/FactsPDF/#feature=css.max-height');
  const detail=page.getByRole('dialog');
  await expect(detail).toBeVisible();
  await expect(detail).toContainText('PDF image matrix');
  await expect(detail).toContainText('FPDF1302');
  await expect(detail).toContainText('object-fit');
});

test('opaque HSL colours expose PDF scope and strict limits',async({page})=>{
 await page.goto('/FactsPDF/');await page.getByRole('button',{name:'English',exact:true}).click();
 await page.goto('/FactsPDF/#feature=css.color');
 const d=page.getByRole('dialog');await expect(d).toBeVisible();
 await expect(d).toContainText('hsl()');await expect(d).toContainText('alpha');await expect(d).toContainText('percentage');
 // Batch 4 (#413) cites the colour channel regression; named-colour and currentColor coverage stay in scope.
 await expect(d.locator('a[href*="CssColorChannelTests.cs"]')).toHaveCount(1);
 await expect(d).toContainText('currentColor');
 await expect(d).toContainText('148 named colours');
 await expect(d).toContainText('hsl(15 150% 50%)');
});


test('bilingual logical-border audit distinguishes LTR painted PDF edges from unsupported writing modes',async({page})=>{
  // Select language before opening the directly linked modal;
  // focus trapping correctly blocks controls behind an open dialog.
  await page.goto(base);
  await page.getByRole('button',{name:'English',exact:true}).click();
  await page.goto(base+'#feature=css.border');
  const panel=page.getByRole('dialog');
  await expect(panel).toBeVisible();
  await expect(panel).toContainText('border-inline');
  await expect(panel).toContainText('border-block');
  await expect(panel).toContainText('actual left/right/top/bottom PDF strokes');
  await expect(panel).toContainText('no new element applicability');
  await expect(panel).toContainText('RTL');
});

test('new LTR border component CSS keeps exact historical PDF evidence after current audit',async({page})=>{
  const {readFile}=await import('node:fs/promises');
  const snapshot=JSON.parse(await readFile(new URL('../data/compatibility.json',import.meta.url)));
  const border=snapshot.features.find(feature=>feature.id==='css.border');
  expect(border.last_audited_commit).toBe('9c72911ab0ee2a49c31a95a2600e0a0e4b142156');
  expect(border.test_reference).toBe('https://github.com/KoalaFacts/FactsPDF/blob/9c72911ab0ee2a49c31a95a2600e0a0e4b142156/tests/FactsPDF.Tests/BorderBandTests.cs');
  const historical='https://github.com/KoalaFacts/FactsPDF/blob/99328f071395d5d7cc1eedad9138f05ee118fb0f/tests/FactsPDF.Tests/LogicalBorderComponentTests.cs';
  expect(border.sources).toContain(historical);
  await page.goto('/FactsPDF/#feature=css.border');
  const details=page.getByRole('dialog');
  await expect(details).toBeVisible();
  // Batch 3 (#411) moves the test reference to the border-band regression; the historical logical-border
  // regression stays a cited source at its exact commit, not the latest global commit.
  await expect(details.locator(`a[href="${border.test_reference}"]`)).toHaveCount(1);
  await expect(details.locator(`a[href="${historical}"]`)).toHaveCount(1);
  await expect(page.locator('#detail-title')).toHaveText('border');
  await expect(details).toContainText('border-inline-width');
});

test('attribute selectors are discoverable as full Chrome 158 matching with explicit failure limits', async({page})=>{
  await page.goto(base+'#q=%5Battr%3Dvalue%5D');
  await page.getByRole('button',{name:'English',exact:true}).click();
  const row=page.getByRole('button',{name:/attr=value/});
  await row.click();
  const details=page.getByRole('dialog');
  await expect(details).toBeVisible();
  await expect(details).toContainText('[attr=value]');
  await expect(details).toContainText('data-*');
  await expect(details).toContainText('Chrome 158');
  await expect(details).toContainText('ASCII');
  await expect(details).toContainText('^=');
  await expect(details).toContainText('substring');
  await expect(details).toContainText('FPDF1203');
  await page.keyboard.press('Escape');
  await expect(details).not.toBeVisible();
});
