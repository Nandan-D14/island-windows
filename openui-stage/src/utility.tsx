import {useState,useEffect,useRef} from "react";
import {defineComponent} from "@openuidev/react-lang";
import {z} from "zod/v4";
import {QRCodeSVG} from "qrcode.react";
import {zipSync} from "fflate";
import {useWidgetState} from "./widgetState";
import {postNativeBridge,subscribeWidgetBus,downloadToWindows} from "./widgetBus";
import {evaluateMathExpression} from "./safeMath";
import "./utility.css";

const titles = {weather:"Local weather",calendar:"Agenda",clock:"World clock",expenses:"Expenses",units:"Units",currency:"Currency",scientific:"Scientific calculator",clipboard:"Clipboard",notes:"Notes",qr:"QR code",files:"File organizer",translate:"Translate",tracking:"Track a package"};
type Tool=keyof typeof titles;
function copy(text:string){postNativeBridge({type:"copy_text",text});}
function Clock(){
 const [now,tick]=useState(()=>new Date());
 const [zones,setZones]=useWidgetState("world.zones",["Asia/Kolkata","Europe/London","America/New_York"]);
 useEffect(()=>{const id=setInterval(()=>tick(new Date()),1000);return ()=>clearInterval(id)},[]);
 const options=(Intl as any).supportedValuesOf("timeZone") as string[];
 return <>{zones.map(zone=>{
 const time=now.toLocaleTimeString("en-GB",{timeZone:zone,hour:"2-digit",minute:"2-digit"});
 const [h,m]=time.split(":").map(Number);
 return <div className="row entry" key={zone}>
 <div className="clock"><i style={{height:12,transform:"rotate("+(30*h+m/2)+"deg)"}}/><i style={{height:19,background:"white",transform:"rotate("+6*m+"deg)"}}/></div>
 <span>{zone.split("/").pop()?.replace(/_/g," ")}<br/><small>{now.toLocaleDateString("en-GB",{timeZone:zone,weekday:"short",day:"numeric",month:"short"})}</small></span>
 <strong style={{fontSize:22}}>{time}</strong><button aria-label={"Remove "+zone} onClick={()=>setZones(zones.filter(z=>z!==zone))}>×</button></div>})}
 <select aria-label="Add city" value="" onChange={e=>setZones([...zones,e.target.value])}><option disabled value="">＋ Add city</option>{options.filter(z=>!zones.includes(z)).map(z=><option key={z}>{z}</option>)}</select></>
}
function Agenda(){
 const [date,setDate]=useState(()=>new Date());
 const [events,save]=useWidgetState<Record<string,string[]>>("agenda.events",{});
 const y=date.getFullYear(),m=date.getMonth(),d=date.getDate();
 const key=(day:number)=>[y,m+1,day].join("-");
 const list=events[key(d)]??[];
 return <><div className="row"><button aria-label="Previous month" onClick={()=>setDate(new Date(y,m-1,1))}>‹</button>
 <strong>{date.toLocaleDateString("en",{month:"long",year:"numeric"})}</strong>
 <button aria-label="Next month" onClick={()=>setDate(new Date(y,m+1,1))}>›</button></div>
 <div className="week">{Array.from("SMTWTFS",(c,i)=><small key={i}>{c}</small>)}
 {Array.from({length:new Date(y,m,1).getDay()},(_,i)=><i key={i}/>)}
 {Array.from({length:new Date(y,m+1,0).getDate()},(_,i)=><button key={i} aria-pressed={d===i+1} onClick={()=>setDate(new Date(y,m,i+1))}>{i+1}{events[key(i+1)]?.length?"·":""}</button>)}</div>
 <small>{date.toDateString()}</small>
 <form className="row" onSubmit={e=>{e.preventDefault();const form=e.currentTarget;const text=String(new FormData(form).get("event")).trim();if(text)save({...events,[key(d)]:[...list,text]});form.reset()}}>
 <input name="event" placeholder="Add event" maxLength={140} required/><button className="primary">Add</button></form>
 {list.map((text,i)=><div className="row entry" key={i}><span>{text}</span><button onClick={()=>save({...events,[key(d)]:list.filter((_,n)=>n!==i)})}>×</button></div>)}</>
}
function Expenses(){
 const [entries,set]=useWidgetState<{name:string;amount:number}[]>("expenses.items",[]);
 const [budget,setBudget]=useWidgetState("expenses.limit",10000);
 const total=entries.reduce((sum,x)=>sum+x.amount,0);
 return <><output>₹{total.toLocaleString("en-IN",{maximumFractionDigits:2})}</output>
 <progress max={budget||1} value={total}/><label className="row">Budget<input type="number" min="1" value={budget} onChange={e=>setBudget(Math.max(1,Number(e.target.value)))}/></label>
 <form className="row" onSubmit={e=>{e.preventDefault();const data=new FormData(e.currentTarget);set([{name:String(data.get("name")),amount:Number(data.get("cost"))},...entries]);e.currentTarget.reset()}}>
 <input name="name" required placeholder="Item"/><input name="cost" required type="number" step=".01" min=".01" placeholder="₹"/><button className="primary">Add</button></form>
 {entries.map((v,i)=><div className="row entry" key={i}><span>{v.name}</span>₹{v.amount.toFixed(2)}<button onClick={()=>set(entries.filter((_,n)=>n!==i))}>×</button></div>)}</>
}
const factors:Record<string,Record<string,number>>={Length:{m:1,km:1000,cm:.01,mi:1609.344,ft:.3048,in:.0254},Mass:{kg:1,g:.001,lb:.45359237,oz:.028349523125},Temperature:{"°C":1,"°F":5/9,K:1},Data:{MiB:1,GiB:1024,KiB:1/1024}};
const offsets:Record<string,number>={"°F":32,K:273.15};
const currencies=["USD","INR","EUR","GBP","JPY","AUD","CAD","CHF","CNY","SGD"];
function Remote({tool,input=""}:{tool:string;input?:string}){
 const [data,set]=useState<Record<string,string>>({});
 const [busy,wait]=useState(false);
 const id=useRef("");
 useEffect(()=>{id.current="";wait(false);set({});return subscribeWidgetBus((ch,p)=>{
 if(ch==="utility"&&id.current&&p.request===id.current){wait(false);set(p as Record<string,string>);}
 })},[tool,input]);
 const title=tool==="currency"?"Get rate":tool==="weather"?"Refresh forecast":"Translate locally";
 return <><button className="primary" disabled={busy} onClick={()=>{
 id.current=crypto.randomUUID();wait(true);postNativeBridge({type:"utility_request",tool,input,request:id.current});
 }}>{busy?"Working…":title}</button>
 {data.error?<div className="error" role="alert">{data.error}</div>:data.result&&<div className={tool==="weather"?"weather":"stack"}>{data.icon&&<b>{data.icon}</b>}<output style={tool==="translate"?{fontSize:17}:undefined}>{data.result}</output><small>{data.detail}</small></div>}</>
}
function Converter({money}:{money:boolean}){
 const [group,change]=useWidgetState("units.group","Length");
 const options=money?currencies:Object.keys(factors[group]);
 const [amount,edit]=useState("1");
 const [from,pick]=useState(options[0]),[to,choose]=useState(options[1]);
 const scale=factors[group];
 const converted=(Number(amount)-(offsets[from]||0))*scale[from]/scale[to]+(offsets[to]||0);
 const units=options.map(u=><option key={u}>{u}</option>);
 return <>{!money&&<select value={group} onChange={e=>{const g=e.target.value;change(g);const keys=Object.keys(factors[g]);pick(keys[0]);choose(keys[1]);}}>{Object.keys(factors).map(g=><option key={g}>{g}</option>)}</select>}
 <input aria-label="Amount" type="number" value={amount} onChange={e=>edit(e.target.value)}/>
 <div className="row"><select aria-label="From" value={from} onChange={e=>pick(e.target.value)}>{units}</select>
 <button aria-label="Swap" onClick={()=>{pick(to);choose(from)}}>⇄</button>
 <select aria-label="To" value={to} onChange={e=>choose(e.target.value)}>{units}</select></div>
 {money?<Remote tool="currency" input={[from,to,amount].join("|")}/>:<output>{Number(converted.toPrecision(10))} {to}</output>}</>
}
function Scientific(){
 const [expr,set]=useWidgetState("scientific.expr","");
 let result="";
 try{const n=evaluateMathExpression(expr);result=Number.isFinite(n)?String(Number(n.toPrecision(12))):"—"}catch{result="—"}
 return <><input aria-label="Expression" value={expr} onChange={e=>set(e.target.value)} placeholder="sin(pi/2)"/><output>{result}</output><small>Radians</small>
 <div className="keys">{["sin(","cos(","tan(","sqrt(","^","7","8","9","/","(","4","5","6","*",")","1","2","3","-","pi","0",".","⌫","+","C"].map(k=><button key={k} onClick={()=>set(k==="C"?"":k==="⌫"?expr.slice(0,-1):expr+k)}>{k}</button>)}</div></>
}
function TextTool({tool}:{tool:Tool}){
 const [note,save]=useWidgetState("note.body","");
 const [draft,edit]=useState("");
 const [clips,store]=useState<string[]>([]);
 const [lang,setLang]=useState("English");
 const [carrier,setCarrier]=useState("UPS");
 const links:Record<string,string>={UPS:"https://www.ups.com/track?tracknum=",FedEx:"https://www.fedex.com/fedextrack/?trknbr=",DHL:"https://www.dhl.com/global-en/home/tracking.html?tracking-id="};
 const text=tool==="notes"?note:draft;
 return <>
 <textarea rows={tool==="notes"?9:3} maxLength={tool==="qr"?600:4000} placeholder={tool==="tracking"?"Tracking number":tool==="clipboard"?"Paste a clip here":"Enter text"} value={text} onChange={e=>tool==="notes"?save(e.target.value):edit(e.target.value)}/>
 {tool==="notes"&&<div className="row"><small>{text.trim()?text.trim().split(/\s+/).length:0} words</small><button onClick={()=>copy(text)}>Copy</button><button onClick={()=>downloadToWindows("note.txt",text,false)}>Export</button></div>}
 {tool==="clipboard"&&<><button disabled={!text} onClick={()=>{store([text,...clips.filter(c=>c!==text)].slice(0,20));edit("")}}>Keep for this session</button>{clips.map((c,i)=><div className="row entry" key={i}><span>{c.slice(0,80)}</span><button onClick={()=>copy(c)}>Copy</button><button onClick={()=>store(clips.filter(x=>x!==c))}>×</button></div>)}</>}
 {tool==="qr"&&text&&<QRCodeSVG value={text} size={232} marginSize={4}/>}
 {tool==="translate"&&<><select value={lang} onChange={e=>setLang(e.target.value)}>{["English","Tamil","Hindi","Spanish","French","German","Japanese"].map(l=><option key={l}>{l}</option>)}</select>{text&&<Remote tool="translate" input={lang+"|"+text}/>}</>}
 {tool==="tracking"&&<div className="row"><select value={carrier} onChange={e=>setCarrier(e.target.value)}>{Object.keys(links).map(k=><option key={k}>{k}</option>)}</select>
 <button disabled={!text.trim()} className="primary" onClick={()=>postNativeBridge({type:"openui_action",event:{type:"open_url",params:{url:links[carrier]+encodeURIComponent(text.trim())}}})}>Track on {carrier}</button></div>}</>
}
function Organizer(){
 const [files,set]=useState<File[]>([]);
 const [status,report]=useState("");
 const group=(file:File)=>({image:"Images",video:"Videos",audio:"Audio",text:"Documents"}[file.type.split("/")[0]]||"Other");
 async function pack(){
 if(files.reduce((n,f)=>n+f.size,0)>20*1024*1024){report("Select up to 20 MB");return}
 try{
 const entries:Record<string,Uint8Array>={};
 for(const file of files){
 const name=file.name.replace(/[/\\:]/g,"_");
 let path=group(file)+"/"+name;
 for(let i=2;path in entries;i++)path=group(file)+"/"+i+"-"+name;
 entries[path]=new Uint8Array(await file.arrayBuffer());
 }
 const reader=new FileReader();
 reader.onload=()=>downloadToWindows("Organized.zip",String(reader.result).split(",")[1]);
 reader.readAsDataURL(new Blob([new Uint8Array(zipSync(entries,{level:0}))]));
 }catch{report("Could not read all files. Select them again.")}
 }
 return <><input type="file" multiple onChange={e=>{set(Array.from(e.target.files??[]));report("")}}/>{Array.from(new Set(files.map(group))).map(g=><div key={g} className="row entry">{g}<strong>{files.filter(f=>group(f)===g).length}</strong></div>)}
 <button className="primary" disabled={!files.length} onClick={pack}>Export sorted ZIP</button>{status}</>
}
const tools=Object.keys(titles) as [Tool,...Tool[]];
export const LiquidUtilityWidget=defineComponent({
 name:"LiquidUtilityWidget",description:"A compact desktop utility. Choose one tool.",props:z.object({tool:z.enum(tools)}),
 component:({props})=>{
 const t=props.tool;
 return <section className="utility"><header>{titles[t]}</header>
 {t==="calendar"?<Agenda/>:t==="clock"?<Clock/>:t==="expenses"?<Expenses/>:t==="units"||t==="currency"?<Converter key={t} money={t==="currency"}/>:t==="weather"?<Remote tool={t}/>:t==="scientific"?<Scientific/>:t==="files"?<Organizer/>:<TextTool key={t} tool={t}/>}</section>
 }
});
