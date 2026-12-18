// Run after npm run build. Requires Playwright and Microsoft Edge.
const { chromium } = require("playwright");
const fs = require("node:fs");
const path = require("node:path");
const http = require('node:http');
const assert = require("node:assert/strict");
const root = path.resolve(__dirname, "../..");
const source = fs.readFileSync(path.join(root, "OpenUiControl.cs"), "utf8");
const demo = [...source.matchAll(/"""(Liquid\w+Widget\(.*?\))"""/g)].map(m=>m[1]);
const single = [...source.matchAll(/w = (Liquid\w+Widget\(.*\))/g)].map(m=>m[1]);
const bundle = fs.readFileSync(path.join(root,"openui-stage/dist/index.html"));
const out = path.join(root,"artifacts","verify");
fs.mkdirSync(out,{recursive:true});

(async()=>{
  const server=http.createServer((req,res)=>{res.setHeader("Content-Type","text/html; charset=utf-8");res.end(bundle);});
  await new Promise(ok=>server.listen(0,"127.0.0.1",ok));
  server.unref();
  const stage="http://127.0.0.1:"+server.address().port+"/";
  const edge = await chromium.launch({channel:"msedge", headless:process.env.HEADLESS==="1", args:["--mute-audio","--disable-background-timer-throttling"]});
  try {
    const page = await edge.newPage({deviceScaleFactor:Number(process.env.ISLAND_TEST_SCALE || 1),viewport:{width:718,height:728}});
    page.setDefaultTimeout(18000);
    const errors = [];
    page.on("pageerror", err=>errors.push(err.message));
    await page.addInitScript(()=>{
      if (parent === window) return;
      window.chrome ??= {};
      window.snapshot = {};
      window.chrome.webview = {
        addEventListener(type,fn){window.send = data=>fn({data});},
        removeEventListener(){},
        postMessage(m){
          if(m.type==="pin") window.send({type:"pin_state",pinned:m.pinned});
          if(m.type==="auto_size") window.measured=m.height;
          if(m.type==="brief"){
            const weather={city:"Bengaluru",degrees:23,description:"Clear",night:false,
              days:["Today","Wed","Thu","Fri","Sat"].map((label,i)=>({label,high:30-i,low:17+i,code:[0,2,3,61,0][i],rain:5+i*9}))};
            const stories=["A new map charts the deepest parts of the ocean","Night trains return to the mountains","What the eclipse revealed about the sun","Fourth story"].map(headline=>({headline,published:"Dec 15 · 08:30",url:"https://www.bbc.com/"+encodeURIComponent(headline)}));
            window.send({type:"bus_event",channel:"brief",payload:{request:m.request,...(m.feed==="weather"?{weather}:{stories})}});
          }
          if(m.type==="widget_state") Object.assign(window.snapshot,m.state);
          if(m.type==="bus_emit") for(let i=0;i<parent.frames.length;i++){
            const f=parent.frames[i];
            if(f!==window) f.send?.({...m,type:"bus_event"});
          }
          if(m.type==="download_file") window.download = m;
        }
      };
    });
    await page.goto(stage);
    const shell = async widths=>{
      await page.setContent('<body style="background:linear-gradient(145deg,#35455b,#161d29);display:flex;flex-wrap:wrap;gap:10px;margin:10px">'+widths.map((width,i)=>'<iframe style="border:0" name="w'+i+'" width="'+width+'" height="'+(widths.length>2?(i<2?280:415):625)+'" src="'+stage+'"></iframe>').join(""),{waitUntil:'load',timeout:45000});
      const frames = await Promise.all((await page.locator("iframe").elementHandles()).map(handle=>handle.contentFrame()));
      assert.equal(frames.length,widths.length);
      await Promise.all(frames.map(f=>f.waitForFunction(()=>!!window.send,null,{timeout:45000})));
      return frames;
    };
    const send=(f,m)=>f.evaluate(m=>window.send(m),m);
    const render=(f,expression,group="a")=>{
      assert(expression);
      return send(f,{type:"render",widgetId:f.name(),workspaceId:group,title:"Demo",code:'root = Stack([w], "column", "none")\nw = '+expression,isStreaming:false});
    };
    const snap=async name=>page.screenshot({path:path.join(out,name+".png")});
    await page.setViewportSize({width:1420,height:521});
    const desk = await shell([388,324,360,298]);
    const examples=[
      ["Newton’s second law","LiquidForcesWidget(10, 80, 30, 0.4)"],
      ["Weather",'LiquidBriefWidget("weather","Bengaluru")'],
      ["World headlines",'LiquidBriefWidget("news")'],
      ["Calculator",'LiquidCalcWidget("Calculator")']
    ];
    await Promise.all(desk.map(async (f,i)=>{
      const [title,widget]=examples[i];
      await send(f,{type:"render",title,code:'root = Stack([w], "column", "none")\nw = '+widget,isStreaming:false});
    }));
    const [force,weather,news,calc]=desk;
    await force.getByText("4.60",{exact:true}).waitFor();
    await weather.getByText("23°",{exact:true}).waitFor();
    await news.getByText("BBC World").waitFor();
    await calc.locator(".aw-calc").waitFor();
    await page.waitForTimeout(700);
    for(const f of desk){
      const height=await f.evaluate(()=>window.measured);
      console.log(f.name(),height);
      await (await f.frameElement()).evaluate((el,h)=>{el.height=h},height);
    }
    await page.waitForTimeout(350);
    await page.locator("iframe").evaluateAll(frames => frames.forEach(frame => frame.style.borderRadius="28px"));
    await snap("desk-revision"+(process.env.ISLAND_TEST_SCALE?"-"+process.env.ISLAND_TEST_SCALE:""));
    for(const f of desk){
      const overflow=await f.locator(".widget-body").evaluate(el=>[el.scrollWidth-el.clientWidth,el.scrollHeight-el.clientHeight]);
      assert(overflow.every(n=>n<=4),"Unexpected overflow "+f.name()+" "+overflow);
    }
    await force.getByRole("slider",{name:"Pull"}).press("Home");
    await force.getByText("At rest",{exact:false}).first().waitFor();
    await force.getByRole("slider",{name:"Pull"}).press("End");
    await force.getByRole("slider",{name:"Angle"}).press("End");
    await force.getByText("Lifts off",{exact:false}).first().waitFor();
    await force.getByRole("button",{name:"Reset"}).click();
    await force.getByRole("button",{name:"Show the math"}).click();
    await force.getByText(/Horizontal pull =/).waitFor();
    await news.getByLabel("Next headlines").click();
    await news.getByText("Fourth story").waitFor();
    await weather.getByText("Wed",{exact:true}).click();
    await weather.getByText("29°",{exact:true}).first().waitFor();
    for(const name of ["2","+","3","×","4","="]) await calc.getByRole("button",{name,exact:true}).click();
    assert.equal(await calc.locator(".aw-calc-val").innerText(),"14");
    await calc.getByLabel("More actions").click();
    await calc.getByText("Save Widget",{exact:true}).waitFor();
    await calc.getByText("Pin to desktop",{exact:true}).click();
    await calc.getByLabel("More actions").click();
    await calc.getByText("Float above apps",{exact:true}).click();
    await calc.getByLabel("More actions").click();
    await calc.getByText("Pin to desktop",{exact:true}).waitFor();
    console.log("Desk checks passed");
    if(process.env.DESK_ONLY) return;
    await page.setViewportSize({width:718,height:728});
    const frames=await shell([340,340,340,340]);
    const [timer,tasks,quiz,progress]=frames;
    await Promise.all(frames.slice(0,3).map((f,i)=>render(f,demo[i])));
    await tasks.getByText("Review notes").waitFor();
    await render(progress,demo[3]);
    const report=async()=>console.log((await progress.locator("body").innerText()).replace(/\n/g," "));

    await progress.getByText(/1\s*\/\s*4/).first().waitFor();
    await report();
    await timer.getByRole("button",{name:"Start",exact:true}).click();
    await progress.getByText("In focus").waitFor();
    await timer.getByRole("button",{name:"Pause",exact:true}).click();
    await progress.getByText("Paused").waitFor();
    await tasks.getByText("Practice questions").click();
    await quiz.getByText("cos(x)",{exact:true}).click();
    await progress.getByText(/2\s*\/\s*4/).first().waitFor();
    await progress.getByText(/1\s*\/\s*2/).first().waitFor();
    await report();
    await snap("study-integrated");
    const saved=await tasks.evaluate(()=>window.snapshot);
    assert.equal(saved["appleWidgets.items"][1].done,true);
    await send(progress,{type:"bus_event",channel:"study",payload:{kind:"study_tasks",done:4,total:4,workspaceId:"b"}});
    await progress.getByText(/2\s*\/\s*4/).first().waitFor();
    await quiz.getByRole("button",{name:"Next card"}).click();
    await quiz.getByText("Limits and matrices",{exact:true}).click();
    await progress.getByText(/to tasks/).click();
    await tasks.getByText(/^Review: /).waitFor();
    await progress.getByText("2/5").first().waitFor();
    const [copy]=await shell([340]);
    await send(copy,{type:"restore_state",state:saved});
    await render(copy,demo[1]);
    await copy.getByText("Practice questions").waitFor();
    assert.equal(await copy.getByRole("checkbox",{name:"Practice questions"}).getAttribute("aria-checked"),"true");
    await render(copy,demo[1].replace("Review notes","A new plan"));
    await copy.getByText("A new plan").waitFor();
    await copy.getByRole('checkbox',{name:'A new plan'}).press("Control+z");
    await copy.getByText("Review notes").waitFor();
    await copy.getByRole('checkbox',{name:'Review notes'}).press("Control+y");
    await copy.getByText("A new plan").waitFor();
    await send(copy,{type:"render",isStreaming:true,code:"root = Stack(["});
    await send(copy,{type:"error",message:"Simulated offline interruption"});
    await copy.getByText("A new plan").waitFor();
    await send(copy,{type:"saved_list",items:[{id:"a",title:"Library test",count:2,preview:[
      {x:10,y:10,w:320,h:260,kind:"Focus"},{x:350,y:10,w:340,h:260,kind:"Graph"}
    ]}]});
    await send(copy,{type:"open_library"});
    await copy.locator("button.library-open svg").waitFor();
    await snap("workspace-library");
    const [focus,sounds] = await shell([340,340]);
    await render(focus,demo[0]);
    await render(sounds,'LiquidAmbientWidget("rain")');
    await sounds.getByText("Sync timer").click();
    await focus.getByRole("button",{name:"Start",exact:true}).click();
    await sounds.getByRole("button",{name:"Pause",exact:true}).waitFor();
    await focus.getByRole("button",{name:"Pause",exact:true}).click();
    await sounds.getByRole("button",{name:"Play",exact:true}).waitFor();
    for(const kind of ["Graph","DataAnalytics","ColorStudio","Travel","SystemMonitor","Groove","FxRack"]){
      const expression=single.find(s=>s.startsWith("Liquid"+kind+"Widget("));
      if(!expression) throw Error("Demo missing: "+kind);
      const [f]=await shell([520]);
      await render(f,expression);
      await f.locator(".aw-root").first().waitFor();
      await f.evaluate(()=>document.fonts.ready);
      console.log(kind,(await f.locator("body").innerText()).replace(/\n/g," ").slice(0,75));
      await f.waitForFunction(()=>document.getAnimations().every(anim=>anim.effect?.getTiming().iterations===Infinity || anim.playState!=="running"),null,{timeout:1400}).catch(()=>{});
      await snap("verified-"+kind);
      if(kind==="Graph"){
        await f.getByLabel("Function plot").click();
        await f.waitForFunction(()=>Math.abs(window.snapshot["GraphWidget.point"]?.x)<0.1);
        await f.getByText("1.8",{exact:true}).waitFor();
        await f.getByRole("slider").first().press("ArrowRight");
        await f.getByText("1.9",{exact:true}).waitFor();
      }
      if(kind==="DataAnalytics"){
        await send(f,{type:"bus_event",channel:"workspace",payload:{kind:"set_chart",chartType:"donut"}});
        await f.locator('button.is-active').filter({hasText:/^donut$/i}).waitFor();
        const upload=f.locator("input[type=file]");
        await upload.setInputFiles({name:"sales.csv",mimeType:"text/csv",buffer:Buffer.from('Name,Sales\r\n"Demo, ""A""\nNorth",20\r\n=2+2,5')});
        await f.getByText("2 rows").waitFor();
        await f.getByRole("button",{name:"Export CSV"}).click();
        assert.match(await f.evaluate(()=>window.download.data), /"'=2\+2"/);
        const {zipSync,strToU8}=require("fflate");
        const book=zipSync({
          "xl/sharedStrings.xml":strToU8("<sst><si><t>Sales</t></si></sst>"),
          "xl/worksheets/sheet1.xml":strToU8('<worksheet><sheetData><row><c r="A1" t="inlineStr"><is><t>City</t></is></c><c r="B1" t="s"><v>0</v></c></row><row><c r="A2" t="inlineStr"><is><t>Chennai</t></is></c><c r="B2"><v>432</v></c></row></sheetData></worksheet>')
        });
        await upload.setInputFiles({name:"sales.xlsx",mimeType:"application/octet-stream",buffer:Buffer.from(book)});
        await f.getByText("Chennai").last().waitFor();
        await f.getByRole("button",{name:"Export JSON"}).click();
        assert.deepEqual(JSON.parse(await f.evaluate(()=>window.download.data)),[{City:"Chennai",Sales:432}]);
      }
      if(kind==="ColorStudio"){
        await f.getByLabel("Hue and saturation wheel").click({position:{x:30,y:15}});
        await f.getByRole("button",{name:"Save Palette"}).click();
        await f.getByRole("button",{name:"Load palette 1"}).click();
      }
      if(kind==="SystemMonitor"){
        await send(f,{type:"native_stats",payload:{cpuPct:16,ramPct:22,diskMiBs:12.5,gpuPct:43}});
        const expand=f.getByLabel("Expand metrics");
        if(await expand.count()) await expand.click();
        await f.getByText(/12.5 MiB/).waitFor();
        await f.getByText(/GPU peak engine/).waitFor();
      }
      if(kind==="Groove"){
        await f.getByRole("slider",{name:/Export/}).press("End");
        await f.waitForFunction(()=>window.download?.filename.endsWith(".wav"),null,{timeout:20000});
        const wav=await f.evaluate(()=>[atob(window.download.data.slice(0,16)),window.download.data.length]);
        assert.equal(wav[0].slice(0,4),"RIFF");
        assert.equal(wav[0].slice(8),"WAVE");
        assert(wav[1]>10000);
      }
    }
    assert.deepEqual(errors,[]);
    console.log("Island browser checks passed");
  } finally {server.close(); await edge.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
