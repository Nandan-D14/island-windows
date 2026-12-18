// Generate a fresh OpenUI program using an installed local model.
const fs = require("node:fs");
const path = require("node:path");
async function run(){
  const response = await fetch("http://127.0.0.1:11434/api/chat",{
    method:"POST",headers:{"Content-Type":"application/json"},
    body:JSON.stringify({model:"qwen3.5:0.8b",think:false,stream:true,options:{temperature:0,num_predict:180},
      messages:[{role:"system",content:'Return only two raw OpenUI lines. First line: root = Stack([w], "column", "none")\nSecond line: w = LiquidFocusWidget("label", minutes, false, "study")\nReplace label and minutes with the requested string and integer.'},
      {role:"user",content:"Make a 17 minute timer called Reading."}]})});
  if(!response.ok)throw Error("Local model unavailable");
  const chunks=[];
  let pending="";
  for await(const part of response.body.pipeThrough(new TextDecoderStream())){
    const lines=(pending+part).split("\n");
    pending=lines.pop();
    for(const line of lines.filter(Boolean)){
      const delta=JSON.parse(line).message?.content;
      if(delta)chunks.push(delta);
    }
  }
  const file=path.resolve(__dirname,"../../artifacts/verify/local-stream.json");
  fs.mkdirSync(path.dirname(file),{recursive:true});
  fs.writeFileSync(file,JSON.stringify(chunks));
  console.log(chunks.length, chunks.join(""));
}
run().catch(e=>{console.error(e);process.exitCode=1});
