// node browser-mixed.cjs <chromium-exe> <search-screenshot> <output-dir>
// dotnet run --project tests/AutoMoveSmokeTest -- --mixed <search-screenshot> <output-dir> <stockfish-exe>
const { chromium } = require('playwright');
const fs = require('node:fs');
const path = require('node:path');
const dir = path.resolve(process.argv[4], "mixed");
fs.mkdirSync(dir,{recursive:true});
const crops = [
  ["Textured blue",1659,366,661,663,16,16,633],
  ["Walnut",800,627,250,258,-4,0,258],
  ["Sky",21,316,250,258,10,14,230],
  ["Cyan",540,684,250,258,-4,0,258],
  ["Blue lined",281,627,250,258,3,7,242],
  ["Sand",800,316,250,258,-4,0,258],
  ["Wood with arrows",281,316,250,258,-1,4,252],
  ["Frost",1319,316,250,258,10,14,230],
  ["Book",1060,627,250,350,52,161,148],
  ["Photo",1319,627,250,258,0,0,0]
];
(async () => {
  const browser = await chromium.launch({executablePath:process.argv[2],headless:true});
  try {
    const page = await browser.newPage({viewport:{width:1616,height:920}});
    await page.route("**/*",route=>route.abort());
    await page.setContent(`<!doctype html><meta charset="utf-8"><style>
    body{margin:0;background:#212225;color:#eee;font:16px Arial;overflow:hidden}
    header{padding:19px 28px;background:#303135;font-size:20px}
    main{padding:16px;display:flex;gap:14px;align-items:flex-start}
    section{display:flex;flex-wrap:wrap;gap:11px;flex:1;align-items:start}
    button{font:inherit;color:#ddd;text-align:left;background:none;border:0;padding:0;cursor:pointer}
    button:nth-child(3n){margin-top:32px}
    button:hover,button[aria-pressed=true]{outline:2px solid #8abee5;border-radius:6px}
    img{display:block;border-radius:8px;margin-bottom:9px}
    aside{background:#16171a;padding:20px;border-radius:12px;position:relative;min-height:180px}
    aside img{margin:42px auto 16px}
    aside span{position:absolute;top:17px}
    </style><header>Chess puzzles</header><main><section></section><aside hidden><span>Image preview</span><img><b></b></aside></main>`);
    const url = "data:image/png;base64,"+fs.readFileSync(process.argv[3]).toString("base64");
    await page.evaluate(async ({url,crops}) => {
      const original=new Image(); original.src=url; await original.decode();
      const p=document.querySelector("aside");
      for(const [i,[name,x,y,w,h]] of crops.entries()){
        const c=document.createElement("canvas"); c.width=w;c.height=h;
        c.getContext("2d").drawImage(original,x,y,w,h,0,0,w,h);
        let b=document.createElement("button"),img=new Image();
        img.src=c.toDataURL("image/png");img.width=[173,202,210,198,231,175,207,216,190,218][i];
        b.append(img,name);document.querySelector("section").append(b);
        b.onclick=()=>{document.querySelectorAll("button").forEach(e=>e.ariaPressed="false");
          b.ariaPressed="true";p.hidden=false; p.querySelector("img").src=img.src;
          p.querySelector("b").textContent=name;};
      }
    },{url,crops});
    const manifest=[];
    const preview=page.locator("aside img");
    async function record(index, size, label, filter="none", hold=false) {
      await page.locator("button").nth(index).click();
      await preview.evaluate(async (img,{size,filter})=>{img.width=size;img.style.filter=filter;await img.decode()},{size,filter});
      const box=await preview.boundingBox();
      const [,x,y,w,h,dx,dy,side]=crops[index];
      const target=[box.x+dx*box.width/w,box.y+dy*box.height/h,side*box.width/w,side*box.height/h].map(Math.round);
      const pointer=[Math.round(box.x+box.width*.72),Math.round(box.y+box.height*.52)];
      await page.mouse.move(...pointer,{steps:8});
      await snap(label,pointer,target);
      if(hold){
        await preview.evaluate(img=>{img.width-=100});
        const rect=await preview.boundingBox();
        await snap(label+"-resize",pointer,[rect.x+dx*rect.width/w,rect.y+dy*rect.height/h,side*rect.width/w,side*rect.height/h].map(Math.round));
      }
    }
    async function snap(name,pointer,expected){
      await page.screenshot({path:path.join(dir,name+".png"),animations:"disabled"});
      const thumbs = await page.locator("section img").evaluateAll((imgs,crops) => imgs.map((img,i)=>{
        const box=img.getBoundingClientRect();
        const [title,,,w,h,dx,dy,side]=crops[i];
        return {title, x:Math.round(box.x+dx*box.width/w), y:Math.round(box.y+dy*box.height/h),
          size:Math.round(side*box.width/w)};
      }).filter(t=>t.size>=180 && t.y+t.size<=innerHeight),crops);
      manifest.push({name,pointer,expected,thumbs});
    }
    for (const [i,size,name,filter] of [
      [0,661,"blue"],[1,520,"wood"],[2,620,"sky"],[3,438,"aqua"],[4,542,"lined"],
      [5,632,"sand"],[6,491,"arrows"],[7,514,"frost"],[0,421,"purple","hue-rotate(86deg)"],
      [0,554,"green","hue-rotate(-84deg)"],[1,434,"walnut","contrast(0.65)"],[8,495,"book"],[9,516,"photo"]
    ]) await record(i,size,name,filter,i===0);
    await page.setViewportSize({width:1231,height:753});
    await record(0,510,"small-window");
    await page.setViewportSize({width:2000,height:1090});
    await record(0,775,"large-window");
    fs.writeFileSync(path.join(dir,"cases.json"),JSON.stringify(manifest,null,2));
    console.log("Edge",browser.version(),manifest.length,"captures");
  } finally {await browser.close()}
})().catch(err=>{console.error(err);process.exitCode=1});
