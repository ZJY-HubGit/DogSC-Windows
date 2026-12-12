// Build-time converter for the two drawing switches in the pinned AppLineIcon.swift.
const fs = require('node:fs');
const crypto = require('node:crypto');
const vm = require('node:vm');
const path = require('node:path');
const root = path.resolve(__dirname, '../..');
const input = fs.readFileSync(path.join(root,'upstream/Sources/DogSCApp/AppLineIcon.swift'));
const hash = crypto.createHash('sha1').update('blob '+input.length+'\0').update(input).digest('hex');
// Git blob at DogSC v0.2.1 (cac5ae55c34ea95197b2edba17fd0173bd688910).
if (hash!=='a8f845c1487c2e3baa2058be14006870f08da27e') throw Error('Unrecognized icon source');
const switches=input.toString('utf8').split('switch kind {').slice(1).map(s=>s.split('\n            }')[0]);
const icons = new Map();
const number=v=>String(+v.toFixed(4));
function draw(source,kind,face) {
  let commands=[],current=false;
  const point=(x,y)=>[x,y], xy=p=>p.map(number).join(',');
  const move=q=>{commands.push('M'+xy(q));current=true};
  const lineTo=q=>commands.push('L'+xy(q));
  const close=()=>{commands.push('Z');current=false};
  const line=points=>{move(points[0]);points.slice(1).forEach(lineTo)};
  const closed=points=>{line(points);close()};
  const ellipse=(x,y,w,h)=>{move([x,y+h/2]);commands.push('a'+number(w/2)+','+number(h/2)+' 0 1 0 '+number(w)+',0 a'+number(w/2)+','+number(h/2)+' 0 1 0 '+number(-w)+',0 Z');current=false};
  const circle=(x,y,r)=>ellipse(x-r,y-r,2*r,2*r);
  const rounded=(x,y,w,h,tl,tr,br,bl)=>{
    const q=(cx,cy,xx,yy)=>commands.push('Q'+xy([cx,cy])+' '+xy([xx,yy]));
    move([x+tl,y]);lineTo([x+w-tr,y]);q(x+w,y,x+w,y+tr);lineTo([x+w,y+h-br]);q(x+w,y+h,x+w-br,y+h);
    lineTo([x+bl,y+h]);q(x,y+h,x,y+h-bl);lineTo([x,y+tl]);q(x,y,x+tl,y);close();
  };
  const box=(x,y,w,h,r=2)=>{r=Math.min(r,w/2,h/2);rounded(x,y,w,h,r,r,r,r)};
  const arc=(c,r,start,end,clockwise)=>{
    const polar=a=>[c[0]+r*Math.cos(a*Math.PI/180),c[1]+r*Math.sin(a*Math.PI/180)];
    (current?lineTo:move)(polar(start));
    const sweep=clockwise?((start-end+720)%360):((end-start+720)%360);
    commands.push('A'+r+','+r+' 0 '+(sweep>180?1:0)+' '+(clockwise?0:1)+' '+xy(polar(end)));
  };
  // Expand the few procedural paths before translating the straight drawing calls.
  if(kind==='star'||kind==='starFilled'){
    if(!source.includes('poly(points)') || face)
      closed(Array.from({length:10},(_,i)=>{const a=-Math.PI/2+i*Math.PI/5,r=i%2?2.9:6.8;return [10+Math.cos(a)*r,10.6+Math.sin(a)*r]}));
    return commands.join(' ');
  }
  source=source.replace(/\/\/[^\n]*/g,'').replace(/\bvar q = Path\(\)/g,'').replace(/p\.addPath\(kind == .deleteRight[^\n]+/g,'')
    .replace(/for i in 0\.\.<8 \{[\s\S]*?\}/,()=>Array.from({length:8},(_,i)=>{const a=i*Math.PI/4;return 'line([('+[10+Math.cos(a)*5.6,10+Math.sin(a)*5.6]+'),('+[10+Math.cos(a)*7.2,10+Math.sin(a)*7.2]+')]);'}).join(''))
    .replace(/for x in \[CGFloat\(6\), 9, 12, 15\] \{ dot\(x, 8.5\) \}/,'[6,9,12,15].forEach(x=>dot(x,8.5))')
    .replace(/for y in \[CGFloat\(6\), 10, 14\] \{ dot\(4.5, y\); line\(\[\(7.5, y\), \(16, y\)\]\) \}/,'[6,10,14].forEach(y=>{dot(4.5,y);line([[7.5,y],[16,y]])})')
    .replace(/for \(x, y, r\)[^\n]+\{ circle\(x, y, r\) \}/,'[[12.4,6.6,.8],[15,9.2,.8],[12.6,11.2,.8],[14.6,13.6,.8],[11.6,14.6,.7]].forEach(v=>circle(...v))')
    .replace(/p\.addEllipse\(in: CGRect\(x: ([^,]+), y: ([^,]+), width: ([^,]+), height: ([^)]+)\)\)/g,'ellipse($1,$2,$3,$4)')
    .replace(/p\.addPath\(Path\(roundedRect: CGRect\(x: ([^,]+), y: ([^,]+), width: ([^,]+), height: ([^)]+)\), cornerRadii: RectangleCornerRadii\(topLeading: ([^,]+), bottomLeading: ([^,]+), bottomTrailing: ([^,]+), topTrailing: ([^)]+)\)\)\)/g,'rounded($1,$2,$3,$4,$5,$8,$7,$6)')
    .replace(/([pq])\.(move|addLine|addQuadCurve|addCurve|closeSubpath|addArc)\(/g,'$2(')
    .replace(/\b(to|control1|control2|control|center|radius|startAngle|endAngle|clockwise): /g,'')
    .replace(/\.degrees\(([-\d.]+)\)/g,'$1').replace(/kind == \.(\w+)/g,(_,id)=>String(id===kind))
    .replace(/\bif ([^{]+?) \{/g,'if ($1) {').replace(/\bbreak\b/g,'')
    .replace(/\b(line|closed|poly)\(\[\((.*?)\)\]\)/g,(_,cmd,points)=>cmd+'([['+points.replace(/\),\s*\(/g,'],[')+']])');
  const pt=kind==='deleteRight'?(x,y)=>[20-x,y]:point;
  const scope={pt,face,closed,poly:closed,line,box,circle,dot:(x,y)=>circle(x,y,.35),ellipse,rounded,move,addLine:lineTo,
    closeSubpath:close,addQuadCurve:(end,q)=>commands.push('Q'+xy(q)+' '+xy(end)),addCurve:(end,c1,c2)=>commands.push('C'+xy(c1)+' '+xy(c2)+' '+xy(end)),addArc:arc};
  try{vm.runInNewContext(source,scope,{timeout:150})}catch(err){throw Error(kind+' '+source+' '+err.message)}
  return commands.join(' ');
}
for(const [index,raw] of switches.entries()){
  const body=raw.split(/\n\s*default:/)[0];
  const cases=[...body.matchAll(/^\s*case\s+([\w., ]+):/gm)];
  for(let i=0;i<cases.length;i++){
    const part=body.slice(cases[i].index+cases[i][0].length,i+1<cases.length?cases[i+1].index:body.length);
    for(const key of cases[i][1].split(',').map(v=>v.trim().slice(1))){
      const layers=icons.get(key)||['','',''];
      if(index===0)layers[0]=draw(part,key,false);
      else {layers[1]=draw(part,key,true);layers[2]=draw(part,key,false);}
      icons.set(key,layers);
    }
  }
}
if(icons.size<100||[...icons.values()].some(x=>!x[0]))throw Error('Missing outline');
fs.writeFileSync(path.join(root,'Windows/MacIcons.tsv'),[...icons].map(([k,lines])=>[k,...lines].join('\t')).join('\n'));
console.log(icons.size+' upstream vector glyphs');
