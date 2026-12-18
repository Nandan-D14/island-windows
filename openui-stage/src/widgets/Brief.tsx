import {useEffect, useState} from "react";
import {defineComponent} from "@openuidev/react-lang";
import {z} from "zod/v4";
import {Sun, Moon, Cloud, CloudRain, CloudSnow, CloudLightning, CloudSun, CloudFog, Droplet, RefreshCw, ArrowUpRight, ChevronRight, ChevronLeft} from "lucide-react";
import {subscribeWidgetBus, postNativeBridge} from "../widgetBus";

type Day = {label:string; low:number; high:number; code:number; rain:number};
type Forecast = {city:string; degrees:number; description:string; night:boolean; days:Day[]};
type Article = {headline:string; url:string; published:string};
type Brief = {weather?:Forecast; stories?:Article[]; error?:string};
function Sky({code, night=false, size=24}:{code:number;night?:boolean;size?:number}){
  const Icon = code>=95 ? CloudLightning : code>=71 && code<=77 || code===85 || code===86 ? CloudSnow :
    code>=51 ? CloudRain : code>=45 ? CloudFog : code===3 ? Cloud : night ? Moon : code===0 ? Sun : CloudSun;
  return <Icon size={size} strokeWidth={1.6} color={code<=2?"#ffe391":"#d5eaff"}/>;
}
function Weather({data}:{data:Forecast}){
  const [day,select]=useState(0);
  const active=data.days[day];
  return <>
    <div className="forecast-now">
      <div><small>{data.city} · {active.label}</small>
        <strong>{day ? active.high : data.degrees}°</strong>
        <div>{day ? "Daytime high" : data.description} · L {active.low}° H {active.high}°</div>
      </div>
      <div><Sky code={active.code} night={!day && data.night} size={54}/>
        <span><Droplet size={13}/>{active.rain}%</span></div>
    </div>
    <div className="forecast-week">{data.days.map((d,i)=><button key={i} aria-pressed={day===i} onClick={()=>select(i)}>
      <small>{d.label}</small><Sky code={d.code}/><b>{d.high}°</b><small>{d.low}°</small>
    </button>)}</div>
  </>;
}
function Headlines({articles}:{articles:Article[]}){
 const [page,select]=useState(0);
 return <>
   <div className="news-list">{articles.slice(page*3,page*3+3).map(a=>
    <button key={a.url} onClick={()=>postNativeBridge({type:"openui_action",event:{type:"open_url",params:{url:a.url}}})}>
      <div>{a.headline}<small>{a.published}</small></div><ArrowUpRight size={16}/>
    </button>)}</div>
   <div className="pages">
     <button disabled={!page} aria-label="Previous headlines" onClick={()=>select(page-1)}><ChevronLeft size={16}/></button>
     {page+1} / {Math.ceil(articles.length/3)}
     <button disabled={(page+1)*3>=articles.length} aria-label="Next headlines" onClick={()=>select(page+1)}><ChevronRight size={16}/></button>
   </div>
 </>;
}
export const LiquidBriefWidget=defineComponent({
 name:"LiquidBriefWidget",description:"Live five-day local forecast or three linked BBC World headlines per page.",
 props:z.object({feed:z.enum(["weather","news"]),city:z.string().optional()}),
 component:({props})=>{
  const {feed,city=""}=props;
  const [data,set]=useState<Brief>({});
  const [revision,refresh]=useState(0);
  const weather=feed==="weather";
  useEffect(()=>{
   set({});
   const request=crypto.randomUUID();
   const off=subscribeWidgetBus((channel,p)=>{
      if(channel==="brief" && p.request===request) set(p as Brief);
   });
   const timer=setTimeout(()=>postNativeBridge({type:"brief",feed,city,request}),150);
   const retry=setInterval(()=>{if(!document.hidden)refresh(n=>n+1)},900000);
   return ()=>{off();clearTimeout(timer);clearInterval(retry)};
  },[feed,city,revision]);
  return <section className={"desk "+(weather?"forecast":"headlines")}>
    {data.weather && <Weather data={data.weather}/>}
    {data.stories && <Headlines articles={data.stories}/>}
    {!data.weather&&!data.stories&&<div role="status">{data.error || "Updating…"}</div>}
    <div className="desk-actions"><small>{weather?"Open-Meteo · °C":"BBC World"}</small>
      <button aria-label="Refresh data" onClick={()=>refresh(n=>n+1)}><RefreshCw size={14}/></button>
    </div>
  </section>
 }
});
