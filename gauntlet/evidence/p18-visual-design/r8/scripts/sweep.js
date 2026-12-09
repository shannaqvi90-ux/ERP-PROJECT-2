(() => {
  const out = [];
  for (const el of document.querySelectorAll('body *')) {
    const r = el.getBoundingClientRect(); if (r.width < 4 || r.height < 4) continue;
    if (r.bottom < 0 || r.top > innerHeight) continue;
    const cs = getComputedStyle(el);
    if (cs.visibility === 'hidden' || el.closest('[aria-hidden=true]')) continue;
    if (/visually-hidden|sr-only/.test(el.className?.toString() || '')) continue;
    if (cs.overflowX === 'visible' && cs.textOverflow !== 'ellipsis') continue;
    if (['auto', 'scroll'].includes(cs.overflowX)) continue;
    const own = [...el.childNodes].some(n => n.nodeType === 3 && n.textContent.trim()) || el.tagName === 'INPUT';
    if (!own) continue;
    let need = el.scrollWidth, has = el.clientWidth, text = el.textContent.trim();
    if (el.tagName === 'INPUT') {
      const c = document.createElement('canvas').getContext('2d'); c.font = `${cs.fontWeight} ${cs.fontSize} ${cs.fontFamily}`;
      text = el.value || el.placeholder; need = Math.ceil(c.measureText(text).width); has = el.clientWidth - parseFloat(cs.paddingLeft) - parseFloat(cs.paddingRight);
    }
    if (need > has + 1) out.push(`${el.tagName.toLowerCase()}.${(el.className?.toString() || '').split(' ')[0]}: "${text.slice(0, 45)}" ${need}>${Math.round(has)}${el.title || el.closest('[title]') ? ' t' : ''}`);
  }
  return out;
})()
