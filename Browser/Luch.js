(() => {
  'use strict';
  if (self !== top || location.origin !== 'https://html.duckduckgo.com' ||
      !/^\/html\/?$/.test(location.pathname)) return;
  const $ = (sel, host = document) => host.querySelector(sel);
  const el = (tag, cls, label) => {
    const node = document.createElement(tag);
    if (cls) node.className = cls;
    if (label) node.textContent = label;
    return node;
  };
  function render() {
    const query = $('input[name="q"]')?.value?.trim() || new URL(location.href).searchParams.get('q');
    const original = $('#links') || $('.results');
    if (!original || !query || $('#challenge-form, .anomaly-modal, iframe[src*="captcha"]') ||
        !$('.result__a, .no-results', original)) return;

    // Keep the provider's entries, ad labels, URLs and pagination forms intact.
    const host = el('div', 'luch');
    const shadow = host.attachShadow({mode:'open'});
    const style = new CSSStyleSheet();
    style.replaceSync(css);
    shadow.adoptedStyleSheets = [style];
    const main = el('main');
    const head = el('header');
    const mark = el('div','logo','Луч');
    const form = el('form');
    form.method='get';
    form.action='https://html.duckduckgo.com/html/';
    form.setAttribute('role','search');
    const input=el('input');
    input.type='search';input.name='q';input.required=true;
    input.autocomplete='off';input.value=query;input.setAttribute('aria-label','Искать в Луче');
    const button=el('button','submit');
    button.title='Найти';button.setAttribute('aria-label','Найти');
    form.append(input,button,el('i','beam'));
    form.onsubmit=e=>{
      input.value=input.value.trim();
      if(!input.value){e.preventDefault();input.focus();}
    };
    head.append(mark,form);
    const nav=el('nav');
    const all=el('span','current','Все');
    nav.append(all);
    for(const [type,label] of [['images','Картинки'],['videos','Видео']]){
      const link=el('a','mode',label);
      const target=new URL('https://duckduckgo.com/');
      target.searchParams.set('q',query);target.searchParams.set('ia',type);target.searchParams.set('iax',type);
      link.href=target.href; nav.append(link);
    }
    const source=el('button','source','DuckDuckGo ↗');
    source.title='Показать исходную выдачу DuckDuckGo';
    nav.append(source);
    const entries=el('section','entries');
    const fragment=original.cloneNode(true);
    fragment.querySelectorAll('script,style,link').forEach(n=>n.remove());
    const results=[...fragment.querySelectorAll('.result')];
    results.forEach((result,i)=>{
      if(i<6)result.classList.add('appear');
      const body=$('.result__body',result) || result;
      const meta=$('.result__extras',body);
      const title=$('.result__title',body);
      if(meta&&title&&title.parentNode===meta.parentNode) title.before(meta);
    });
    for(const control of fragment.querySelectorAll('input[type="submit"]')){
      if(/^next/i.test(control.value))control.value='Дальше';
      if(/^previous/i.test(control.value))control.value='Назад';
    }
    const empty=$('.no-results',fragment);
    if(empty&&!$('.result__a',fragment)){
      empty.replaceChildren(el('h2','','Ничего не найдено'),el('p','','Попробуй изменить запрос'));
    }
    entries.append(fragment);
    for(const pager of document.querySelectorAll('.nav-link')){
      if(!original.contains(pager))entries.append(pager.cloneNode(true));
    }
    main.append(head,nav,entries);shadow.append(main);
    const oldTitle=document.title;
    const page=document.body;
    const oldBody=page.getAttribute('style');
    const oldHtml=document.documentElement.getAttribute('style');
    const nodes=Array.from(page.childNodes);
    const restore=(n,style)=>style===null?n.removeAttribute('style'):n.setAttribute('style',style);
    source.onclick=()=>{
      document.title=oldTitle;
      page.replaceChildren(...nodes);restore(page,oldBody);restore(document.documentElement,oldHtml);
      window.scrollTo(0,0);
    };
    page.replaceChildren(host);
    document.title=query+' — Луч';
    document.documentElement.style.cssText='background:#08080b!important; color-scheme:dark;overflow:auto!important';
    page.style.cssText='margin:0!important;padding:0!important;background:#08080b!important;min-height:100vh;width:100%!important;max-width:none!important';
    host.style.cssText='display:block!important;width:100%!important';
  }
  const css = `
  :host{color-scheme:dark}
  *{box-sizing:border-box}
  main{background:radial-gradient(ellipse 75% 420px at 48% -240px,#292b3d,transparent),#08080b;color:#f5f5fa;padding:38px max(5vw,calc((100vw - 830px)/2)) 70px;min-height:100vh;font:15px/1.5 "Segoe UI",sans-serif;text-align:left;overflow-wrap:anywhere;--out:cubic-bezier(.23,1,.32,1)}
  header,header form,nav,.logo,.result__extras__url,.result__extras,.result__icon__img{display:flex;align-items:center}
  header{gap:30px}
  .logo{gap:9px;font-size:26px;font-weight:600;letter-spacing:-1px}
  .logo:before{content:"";width:40px;height:40px;background:linear-gradient(115deg,#858594 5%,white 60%,#aeb4d8 92%);clip-path:polygon(0 90%,46% 10%,63% 10%,18% 90%,30% 90%,68% 28%,77% 44%,49% 90%,61% 90%,82% 55%,100% 90%)}
  header form{position:relative;flex:1;min-width:0;background:linear-gradient(120deg,#1d1d23,#101014);border:1px solid #393941;border-radius:32px;padding:8px 10px 8px 23px;box-shadow:0 6px 36px #0005}
  header form:focus-within{border-color:#9c9fb9}
  input,button{font:inherit;color:inherit;background:none;border:0}
  input[type=search]{flex:1;min-width:0;font-size:17px;outline:0;margin-right:12px}
  button,input[type=submit]{cursor:pointer}
  button:focus-visible,a:focus-visible,input[type=submit]:focus-visible{outline:2px solid #b1b8ef;outline-offset:3px}
  .submit{height:38px;width:38px;border-radius:50%;background:#ebebf3;position:relative;color:#15151b;transition:transform 160ms var(--out)}
  .submit:active{transform:scale(.97)}
  .submit:before,.submit:after{content:"";position:absolute}
  .submit:before{width:12px;height:12px;border-radius:50%;border:1.75px solid;left:10px;top:10px}
  .submit:after{height:1.75px;width:8px;top:25px;left:21px;background:currentColor;transform:rotate(45deg)}
  .beam{position:absolute;height:2px;bottom:-1px;left:6%;width:88%;overflow:hidden;filter:drop-shadow(0 0 5px #93b4ff);pointer-events:none}
  .beam:after{content:"";display:block;width:100%;height:100%;background:linear-gradient(90deg,transparent 23%,#929aff 43%,white 50%,#a1cfff 57%,transparent 77%);opacity:0}
  nav{margin:12px 0 4px;gap:26px;color:#adaebc;font-size:14px;border-bottom:1px solid #25252c}
  nav>*{padding:15px 0;white-space:nowrap}
  .current{color:white;position:relative}
  .current:after{content:"";height:2px;background:#d6d8ff;box-shadow:0 -1px 12px #969afa;position:absolute;bottom:-1px;left:0;right:0}
  .source{margin-left:auto;font-size:13px;color:#989aaa}
  a{color:inherit;text-decoration:none}
  .result{padding:24px 0 26px;border-bottom:1px solid #222228}
  .result__extras__url,.result__extras{gap:10px;color:#b8bac8;font-size:13px;min-width:0}
  .result__extras__url{overflow:hidden}
  .result__url{display:block;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;max-width:100%}
  .result__icon{display:grid;place-items:center;min-width:27px;height:27px;border-radius:9px;background:#1a1b22}
  .result__icon__img{width:16px;height:16px}
  .result__title,h2{font-size:clamp(20px,2.1vw,24px);color:#e0e3ff;font-weight:500;line-height:1.3;letter-spacing:-.4px;margin:9px 0 7px}
  .result__a:visited{color:#c6b8ed}
  .result__snippet,p{display:block;color:#b2b3bf;line-height:1.65;font-size:15px;margin:0}
  .result__snippet b{font-weight:600;color:#d4d5e0}
  .result__badge,.badge--ad,.result__sponsored{font-size:13px;color:#e0c599;margin-right:8px}
  .result__image,.result__image__img,.result__check{display:none}
  .result__sitelinks,.result__sitelink{font-size:14px;color:#aab1ea;margin-top:8px}
  .nav-link{display:inline-block;margin:26px 12px 0 0}
  input[type=submit]{background:#18191f;border:1px solid #34353d;padding:11px 22px;border-radius:24px}
  @keyframes reveal{from{opacity:0;transform:translateY(8px)}}
  @keyframes beam{0%{transform:translateX(-84%);opacity:0}40%,60%{opacity:1}100%{transform:translateX(84%);opacity:0}}
  @keyframes fade{from{opacity:0}}
  @media(prefers-reduced-motion:no-preference){
    .beam:after{animation:beam 800ms cubic-bezier(.77,0,.175,1) both}
    .appear{animation:reveal 250ms var(--out) both}
    .appear:nth-child(2){animation-delay:50ms}
    .appear:nth-child(3){animation-delay:90ms}
    .appear:nth-child(n+4){animation-delay:120ms}
  }
  @media(prefers-reduced-motion:reduce){.entries{animation:fade 150ms var(--out)}.submit:active{transform:none}}
  @media(hover:hover) and (pointer:fine){.result__a:hover{color:white;text-decoration:underline;text-underline-offset:4px}nav a:hover,.source:hover{color:white}input[type=submit]:hover{background:#292a35}}
  @media(max-width:680px){header{gap:16px}.logo{font-size:21px}.logo:before{width:30px;height:30px}main{padding-top:23px}nav{gap:18px}}
  `;
  if(document.readyState==='loading')document.addEventListener('DOMContentLoaded',render,{once:true});
  else render();
})();
