import { useState, useId } from "react";
import { defineComponent } from "@openuidev/react-lang";
import { z } from "zod/v4";
import { RotateCcw, ChevronDown } from "lucide-react";
import { useWidgetState } from "../widgetState";
import "./desk.css";

const clamp = (v:number, min:number, max:number) => Math.max(min, Math.min(max,v));
const fmt = (v:number) => Number(v.toFixed(2)).toString();

export const LiquidForcesWidget = defineComponent({
  name: "LiquidForcesWidget",
  description: "Explore Newton's second law. A block on a level floor is pulled upward at an angle. Inputs in kg, N, degrees above horizontal, friction coefficient.",
  props: z.object({
    mass: z.number().optional(), pull: z.number().optional(),
    angle: z.number().optional(), friction: z.number().optional(),
  }),
  component: ({props}) => {
    const defaults = {mass: clamp(props.mass ?? 10,1,100), pull:clamp(props.pull ?? 80,0,500),
      angle:clamp(props.angle ?? 30,0,90), friction:clamp(props.friction ?? 0.4,0,1)};
    const [values,change] = useWidgetState("forces.values", defaults);
    const [steps,expand] = useState(false);
    const id = useId().replace(/:/g,"");
    const {mass,pull,angle,friction} = values;
    const radians = angle*Math.PI/180;
    const weight = mass*9.81;
    const horizontal = pull*Math.cos(radians);
    const vertical = pull*Math.sin(radians);
    const normal = Math.max(0, weight-vertical);
    const drag = Math.min(horizontal, friction*normal);
    const net = horizontal-drag;
    const ax = net/mass;
    const ay = Math.max(0, vertical-weight)/mass;
    const status = ay>0 ? "Lifts off" : ax>1e-8 ? "Moves right" : "At rest";
    const scale = 67/Math.max(weight,pull);
    const vectors = [
      {label:"Pull",color:"#80eacc",x:horizontal*scale,y:-vertical*scale},
      {label:"Friction",color:"#ffa675",x:-drag*scale,y:0},
      {label:"Weight",color:"#8fc3ff",x:0,y:weight*scale},
      {label:"Normal",color:"#f5df90",x:0,y:-normal*scale}
    ];
    const knobs = [
      ["pull","Pull","N",0,Math.max(150,defaults.pull),1],
      ["angle","Angle","°",0,90,1],
      ["mass","Mass","kg",1,Math.max(30,defaults.mass),1],
      ["friction","Friction","",0,1,0.01]
    ] as const;
    return <section className="desk force">
      <div className="force-result">
        <div><small>Horizontal acceleration</small>
          <div><strong>{ax.toFixed(2)}</strong> m/s²</div>
        </div>
        <div className="force-status">{status}<small>{ay>0 ? "↑ "+fmt(ay)+" m/s²" : fmt(net)+" N net"}</small></div>
      </div>
      <svg viewBox="0 0 330 188" role="img" aria-label={"Force diagram. "+status}>
        <defs>
          <pattern id={id+"grid"} width="16" height="16" patternUnits="userSpaceOnUse">
            <circle cx="2" cy="2" r=".8" fill="#bcecf0" opacity=".17"/>
          </pattern>
          <linearGradient id={id+"box"} x2="0" y2="1"><stop stopColor="#47716c"/><stop offset="1" stopColor="#203e40"/></linearGradient>
        </defs>
        <rect width="330" height="188" fill={"url(#"+id+"grid)"}/>
        <path d="M14 121H316" stroke="#668689" strokeWidth="1.5"/>
        {Array.from({length:28},(_,i)=><path key={i} d={"M"+(20+i*10)+" 123l-5 5"} stroke="#668689" opacity=".45"/>)}
        <rect x="131" y="73" width="68" height="47" rx="7" fill={"url(#"+id+"box)"} stroke="#98c8be"/>
        <path d="M165 95H298" stroke="#dff" opacity=".38" strokeDasharray="3 4"/>
        {angle>5 && pull>0 && <path d={"M209 95 A44 44 0 0 0 "+(165+44*Math.cos(radians))+" "+(95-44*Math.sin(radians))} fill="none" stroke="#80eacc"/>}
        {vectors.map(({label,x,y,color},i)=>
          <g key={label} fill={color}>
            {Math.hypot(x,y)>1 && <g transform={"translate(165 95) rotate("+Math.atan2(y,x)*180/Math.PI+")"}>
              <path d={"M0 0H"+Math.hypot(x,y)} stroke={color} strokeWidth="2.5"/>
              <path transform={"translate("+Math.hypot(x,y)+" 0)"} d="M3 0L-6 -5V5Z"/>
            </g>}
            <text x={[308,19,165,138][i]} y={[43,89,181,20][i]} textAnchor={(["end","start","middle","end"] as const)[i]} fontSize="12" fontWeight="550">
              {label} {fmt([pull,drag,weight,normal][i])} N
            </text>
          </g>)}
        <circle cx="165" cy="95" r="4" fill="white"/>
      </svg>
      <div className="knobs">{knobs.map(([key,label,unit,min,max,step])=>
        <label key={key}><span>{label}<b>{fmt(values[key])} {unit}</b></span>
          <input type="range" aria-label={label} min={min} max={max} step={step} value={values[key]}
            onChange={e=>change({...values,[key]:e.currentTarget.valueAsNumber})}/>
        </label>)}</div>
      <div className="desk-actions">
        <button aria-expanded={steps} onClick={()=>expand(!steps)}>Show the math <ChevronDown size={15}/></button>
        <button onClick={()=>change(defaults)}><RotateCcw size={14}/> Reset</button>
      </div>
      {steps && <div className="force-math">
        <div>Horizontal pull = {pull} cos({angle}°) = {fmt(horizontal)} N</div>
        <div>Normal = max(0, {fmt(weight)} − {fmt(vertical)}) = {fmt(normal)} N</div>
        <div>Friction = min({fmt(horizontal)}, {fmt(friction)} × {fmt(normal)}) = {fmt(drag)} N</div>
        <div>aₓ = ({fmt(horizontal)} − {fmt(drag)}) / {mass} ≈ {fmt(ax)} m/s²</div>
        <small>Starts at rest on a level floor. Same friction coefficient at rest and in motion.</small>
      </div>}
    </section>;
  }
});
