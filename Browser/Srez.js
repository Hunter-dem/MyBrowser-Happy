(function(key,expected,enabled){
  'use strict';
  if(self!==top || !['https:','http:'].includes(location.protocol) || location.hostname!==expected)return;
  const previous=window[key];
  if(!enabled){previous?.off?.();return;}
  if(previous)return;

  const yt=location.hostname==='youtube.com'||location.hostname.endsWith('.youtube.com')||
    location.hostname==='youtube-nocookie.com'||location.hostname.endsWith('.youtube-nocookie.com');
  const common=[
    'ins.adsbygoogle','[data-ad-client^="ca-pub-"]','[data-google-query-id][id^="div-gpt-ad"]',
    '[id^="div-gpt-ad-"]','[id^="google_ads_iframe_"]','[id^="google_ads_frame"]',
    '[id^="yandex_rtb_"]','[id^="yandex_ad_"]','[id^="adfox_"]','[id^="adfox-"]',
    '[data-ad-slot][data-ad-format]','[data-ad-unit-path]','[data-advertisement-id]',
    'iframe[src*="//ads.pubmatic.com/"]','iframe[src*=".doubleclick.net/"]',
    'iframe[src*="//adfox.ru/"]','iframe[src*="//an.yandex.ru/"]','iframe[src*=".googlesyndication.com/"]',
    'iframe[title="Advertisement"]','iframe[title="Реклама"]',
    '.advertisement','.advertisement-container','.ad-container','.ads-container','.ad-slot',
    '.ad-wrapper','.ad-banner','.ad-unit','.ad-placement','.ad-box','.banner-ad','.banner-ads',
    '.adsbygoogle','.sponsored-ad','.sponsored-post','.native-ad','.ads-block','.adv-block',
    '#ad-banner','#ad-container','#ad-wrapper','#ad-top','#top-ad','#bottom-ad','#ad-sidebar',
    '#advertisement','#adsense','#adblock-container [data-ad-slot]'
  ];
  const videoBlocks=[
    'ytd-ad-slot-renderer','ytd-display-ad-renderer','ytd-promoted-video-renderer',
    'ytd-promoted-sparkles-web-renderer','ytd-in-feed-ad-layout-renderer','ytd-search-pyv-renderer',
    'ytd-action-companion-ad-renderer','ytd-video-masthead-ad-v3-renderer','ytd-banner-promo-renderer',
    'ytd-companion-slot-renderer','ytd-engagement-panel-section-list-renderer[target-id="engagement-panel-ads"]',
    'ytd-promoted-sparkles-text-search-renderer','ytd-statement-banner-renderer[is-ad]',
    'ytm-promoted-sparkles-web-renderer','ytm-promoted-video-renderer','ytm-display-ad-renderer',
    'ytm-ad-slot-renderer','yt-ad-slot-view-model','yt-mealbar-promo-renderer[is-ad]',
    '#masthead-ad:not(:empty)','#player-ads:not(:empty)','.ytp-ad-image-overlay',
    '.ytp-ad-overlay-slot','.ytp-ad-text-overlay','.ytp-ad-survey','.ytp-ad-overlay-flyout-cta'
  ];
  const selector=(yt?common.concat(videoBlocks):common).join(',');
  const attr='data-'+key.toLowerCase();
  const rule='['+attr+']{display:none!important;visibility:hidden!important}';
  let sheet,style,closed=false,timer=0,skipTimer=0,hidden=0,skipped=0,attempted=false;
  const seen=new WeakSet(),queue=new Set();
  try{
    sheet=new CSSStyleSheet();sheet.replaceSync(rule);
    document.adoptedStyleSheets=[...document.adoptedStyleSheets,sheet];
  }catch{
    style=document.createElement('style');style.textContent=rule;
    (document.head||document.documentElement)?.append(style);
  }
  function hide(el){
    if(yt)el=el.closest('ytd-rich-item-renderer,ytd-rich-section-renderer:has(> #content > ytd-ad-slot-renderer),ytm-rich-item-renderer')||el;
    if(el.matches('html,body,main,video,audio,form,button,input')||el.querySelector('input[type="password"],#movie_player'))return;
    if(!seen.has(el)){seen.add(el);hidden++;}
    if(!el.hasAttribute(attr))el.setAttribute(attr,'');
  }
  function scan(root){
    if(!root.isConnected)return;
    if(root.nodeType===1&&root.matches(selector))hide(root);
    for(const node of root.querySelectorAll(selector))hide(node);
  }
  function flush(){
    timer=0;
    if(closed)return;
    if(queue.size>65)scan(document);
    else for(const node of queue){
      if(!queue.has(node.parentElement))scan(node);
    }
    queue.clear();
  }
  function checkPlayer(){
    if(closed||!yt)return;
    const player=document.querySelector('#movie_player.ad-showing,#movie_player.ad-interrupting,.html5-video-player.ad-showing');
    if(!player){attempted=false;return;}
    const b=player.querySelector('button.ytp-skip-ad-button,button.ytp-ad-skip-button-modern,button.ytp-ad-skip-button,.ytp-skip-ad-button button');
    if(!b||b.disabled||b.getAttribute('aria-disabled')==='true'||!b.getClientRects().length||
       getComputedStyle(b).visibility!=='visible'){attempted=false;return;}
    if(attempted)return;
    attempted=true;
    b.click();
    skipped++;
  }
  const obs=new MutationObserver(records=>{
    for(const change of records){
      for(const node of change.addedNodes)if(node.nodeType===1&&queue.size<70)queue.add(node);
      if(yt&&['masthead-ad','player-ads'].includes(change.target.id)&&queue.size<70)queue.add(change.target);
      if(change.type==='attributes'&&queue.size<70)queue.add(change.target);
    }
    if(!timer&&queue.size)timer=setTimeout(flush,80);
  });
  const api={
    stats:()=>[hidden,skipped],
    off:()=>{
      closed=true;obs.disconnect();queue.clear();clearTimeout(timer);clearInterval(skipTimer);
      if(sheet)document.adoptedStyleSheets=document.adoptedStyleSheets.filter(s=>s!==sheet);
      style?.remove();
      document.querySelectorAll('['+attr+']').forEach(n=>n.removeAttribute(attr));
      delete window[key];
    }
  };
  Object.defineProperty(window,key,{value:api,configurable:true});
  obs.observe(document,{subtree:true,childList:true,attributeFilter:['data-ad-slot','data-ad-client','data-google-query-id']});
  scan(document);
  if(yt){skipTimer=setInterval(checkPlayer,350);checkPlayer();}
})
