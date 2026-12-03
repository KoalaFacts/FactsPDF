const localeKey = 'factspdf.locale';

export function readLocale(storage?: Storage | Pick<Storage, 'getItem'>): 'en' | 'zh' {
  try {
    return (storage ?? globalThis.localStorage)?.getItem(localeKey) === 'zh' ? 'zh' : 'en';
  } catch {
    return 'en';
  }
}

export function saveLocale(locale: string, storage?: Storage | Pick<Storage, 'setItem'>): void {
  try {
    (storage ?? globalThis.localStorage)?.setItem(localeKey, locale === 'zh' ? 'zh' : 'en');
  } catch {
    /* Storage can be unavailable; the page must still work. */
  }
}

export const statusLabels: Record<'en' | 'zh', Record<string, string>> = {
  en: {
    full: 'Full',
    partial: 'Partial',
    none: 'None',
    unverified: 'Unverified',
    'no-effect': 'No printed effect',
  },
  zh: {
    full: '完全一致',
    partial: '部分支持',
    none: '不支持',
    unverified: '未验证',
    'no-effect': '无打印效应',
  },
};

export const productStatusLabels: Record<'en' | 'zh', Record<string, string>> = {
  en: {
    full: 'Full within scope',
    partial: 'Partial',
    none: 'Unsupported',
    unknown: 'Unverified',
    na: 'Not applicable',
  },
  zh: {
    full: '范围内完整支持',
    partial: '部分支持',
    none: '不支持',
    unknown: '未验证',
    na: '不适用',
  },
};

export const areaLabels: Record<'en' | 'zh', Record<string, string>> = {
  en: {
    css: 'CSS properties',
    html: 'HTML elements',
    attr: 'HTML attributes',
    selector: 'Selectors',
    atrule: 'At-rules',
    function: 'CSS functions',
    script: 'Writing systems',
  },
  zh: {
    css: 'CSS 属性',
    html: 'HTML 元素',
    attr: 'HTML 属性',
    selector: '选择器',
    atrule: 'At 规则',
    function: 'CSS 函数',
    script: '文字与书写系统',
  },
};

export const exclusionLabels: Record<'en' | 'zh', Record<string, string>> = {
  en: {
    javascript: 'Requires JavaScript',
    testharness: 'testharness.js assertions',
    crash: 'Crash tests',
    manual: 'Manual interaction tests',
    'server-substitution': 'Server substitution / pipes',
    'embedded-or-media': 'Embedded documents or media',
    scrollbars: 'Scrollbars / interactive overflow',
    animation: 'CSS animations / transitions',
  },
  zh: {
    javascript: '需要执行 JavaScript',
    testharness: 'testharness.js 脚本断言',
    crash: '崩溃测试',
    manual: '人工交互测试',
    'server-substitution': '服务端变量替换',
    'embedded-or-media': '嵌入文档或音视频媒体',
    scrollbars: '滚动条交互测试',
    animation: 'CSS 动画与过渡',
  },
};
