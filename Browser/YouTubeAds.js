(function(key,exceptions){
  'use strict';
  if(self!==top || location.protocol!=='https:' ||
     !['www.youtube.com','youtube.com','m.youtube.com','music.youtube.com','www.youtube-nocookie.com'].includes(location.hostname) ||
     exceptions.includes(location.hostname) || window[key])return;

  // Only standalone ad metadata on an already playable video. Do not touch
  // permissions, playback status, content URLs, media bytes or user controls.
  let enabled=true, filtered=0;
  function clean(player){
    if(!enabled || !player || player.playabilityStatus?.status!=='OK' || !player.videoDetails?.videoId)return false;
    let changed=false;
    for(const field of ['adPlacements','playerAds','adSlots']){
      if(Array.isArray(player[field])&&player[field].length){
        try{player[field]=[];changed=true;}catch{}
      }
    }
    if(changed)filtered++;
    return changed;
  }
  const prop='ytInitialPlayerResponse';
  let value,installed=false;
  const get=()=>value;
  const set=v=>{value=v;clean(v)};
  try{
    const old=Object.getOwnPropertyDescriptor(window,prop);
    if(!old||(old.configurable&&old.writable)){
      value=window[prop];clean(value);
      Object.defineProperty(window,prop,{get,set,configurable:true,enumerable:true});
      installed=true;
    }else if('value' in old)clean(old.value);
  }catch{}

  function playerRequest(response){
    if(!enabled||!response.url)return false;
    try{
      const url=new URL(response.url);
      return url.origin===location.origin && url.pathname==='/youtubei/v1/player';
    }catch{return false;}
  }
  const proto=Response.prototype, origJson=proto.json, origText=proto.text;
  function json(){
    const result=origJson.apply(this,arguments);
    return playerRequest(this)?result.then(v=>{clean(v);return v}):result;
  }
  function text(){
    const result=origText.apply(this,arguments);
    if(!playerRequest(this))return result;
    return result.then(raw=>{
      if(!enabled || !/"(?:adPlacements|playerAds|adSlots)"\s*:/.test(raw))return raw;
      try{
        const data=JSON.parse(raw);
        if(clean(data))return JSON.stringify(data);
      }catch{}
      return raw;
    });
  }
  function off(){
    enabled=false;
    if(proto.json===json)proto.json=origJson;
    if(proto.text===text)proto.text=origText;
    if(installed&&Object.getOwnPropertyDescriptor(window,prop)?.get===get){
      Object.defineProperty(window,prop,{value,writable:true,configurable:true,enumerable:true});
    }
    delete window[key];
  }
  Object.defineProperty(window,key,{value:{off,count:()=>filtered},configurable:true});
  try{proto.json=json;proto.text=text;}catch{}
})
