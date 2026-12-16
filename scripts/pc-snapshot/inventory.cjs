const fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto'),assert=require('node:assert/strict')
const root=path.resolve(process.argv[2]),out=path.resolve(process.argv[3])
assert(!out.toLowerCase().startsWith(root.toLowerCase()))
fs.mkdirSync(out)
const read=f=>fs.readFileSync(path.join(root,f)),save=(f,s)=>fs.writeFileSync(path.join(out,f),s),json=(f,x)=>save(f+'.json',JSON.stringify(x,null,2))
function csv(f,a){let keys=Object.keys(a[0]);save(f+'.csv','\ufeff'+[keys,...a.map(x=>keys.map(k=>x[k]))].map(row=>row.map(x=>'"'+String(x).replaceAll('"','""')+'"').join(',')).join('\r\n'))}
const ref=fs.readFileSync(path.join(__dirname,'../../docs/research/PC16_SOURCES.csv'),'utf8')
 .trim().split(/\r?\n/).slice(1).map(line=>{const [name,size,sha256]=line.split(',');return {name,size,sha256}}),files=[],matches=[],heads=[]
assert.equal(ref.length,16)
for(let f of fs.readdirSync(root,{recursive:true}).sort()){
 if(!fs.lstatSync(path.join(root,f)).isFile())continue
 f=f.replaceAll('\\','/')
 if(/^info\/|^Photo\/|^mer\/|^Download\/|Thumbs\.db$/i.test(f))continue
 if(!/^(cursor|data|font|images|jma|menu|pic|sound|sty|txt|upimg|voice)\/|^(aLogin\.exe|Main\.exe|ijl15\.dll|rodraw2\.dll|[FS]info\.txt|index[12]?s?\.html?|isp1\.dat|MsgSkin\.txt|PackagesVersion_z\.dat|SERVER\.INI|web0\.dat|(?:un)?WL\.ico)$/i.test(f)) continue
 let b=read(f),sha256=crypto.createHash('sha256').update(b).digest('hex'),ext=path.extname(f).slice(1).toLowerCase()
 let type=({ '4d5a':'MZ','424d':'BMP','ffd8':'JPEG','6a61':'ja','6a78':'jx','4749':'GIF','5249':'RIFF/'+b.toString('ascii',8,12)})[b.subarray(0,2).toString('hex')]||ext
 if(type==='MZ'){let h=b.readUInt32LE(60);assert.equal(b.readUInt32LE(h),17744);type='PE '+b.readUInt16LE(h+4).toString(16)+' '+ext}
 files.push({path:f,bytes:b.length,sha256,type})
 if(/^data\//i.test(f))heads.push({path:f,sha256,offset:0,type:'bytes[32]',encoding:'hex',raw:b.subarray(0,32).toString('hex')})
}
for(let x of ref){let f=files.find(y=>y.path.toLowerCase()==='data/'+x.name.toLowerCase().split('.bak')[0].split('.warp')[0]);assert(f);matches.push({reference:x.name,referenceSHA256:x.sha256,path:f.path,sha256:f.sha256,identical:x.sha256===f.sha256})}
for(let [n,a] of Object.entries({inventory:files,comparison:matches,headers:heads})){json(n,a);csv(n,a)}
console.log(files.length,matches.filter(x=>x.identical).map(x=>x.reference))

const byName=f=>files.find(x=>x.path===f).sha256
const item='data/Item.Dat',traffic='data/TrafficSetting.txt'
assert.equal(byName(item),'8cac2e7382b8849101d08debf4f07fc1b797b0b326774740231011e90e597541')
assert.equal(byName(traffic),'1e4b52dbe32c1aaa3d66c72c0813c23364282e74da704aece85e34b0060594fc')
const items=read(item),ids=new Map()
for(let i=451;i<items.length;i+=451){
 const candidate=((items.readUInt16LE(i+16)^0xefc3)-9)&65535
 assert(!ids.has(candidate))
 ids.set(candidate,i+16)
}
const links=[],settings=read(traffic)
for(const m of settings.toString('latin1').matchAll(/^([0-9]{5})\s/gm)){
 const candidate=Number(m[1])
 links.push({trafficHash:byName(traffic),trafficOffset:m.index,candidate,itemHash:byName(item),itemOffset:ids.get(candidate)??'',status:'Hypothesis'})
 if(links.length===13)break
}
assert.equal(links.filter(x=>x.itemOffset!=='').length,7)
json('traffic',links)
csv('traffic',links)


const formula='data/Formula.dat',eve='data/eve.Emg'
assert.equal(byName(formula),ref.find(x=>x.name==='Formula.dat').sha256)
assert.equal(byName(eve),'a522df9e0d8dd95dc298f58c3d36085c7ef5a9c5bfa80a02c518d0bb1fb09e56')
const f=read(formula),b=read(eve)
const floats=Array.from({length:20},(_,i)=>({
 sha256:byName(formula),offset:1+8*i,type:'float64LE',value:f.readDoubleLE(1+8*i),rule:'Unknown'
}))
assert.deepEqual(floats.slice(0,4).map(x=>x.value),[2,1.4,1,0.6])
const entries=Array.from({length:b.readUInt32LE(8)},(_,i)=>{
 const offset=12+10*i
 return {sha256:byName(eve),offset,a:b.readUInt16LE(offset),b:b.readUInt16LE(offset+2),
  start:b.readUInt32LE(offset+4),length:b.readUInt16LE(offset+8)}
})
assert.equal(entries.length,1109)
assert.equal(new Set(entries.map(x=>x.a)).size,1109)
assert.equal(entries.filter(x=>x.a!==x.b).length,73)
for(const [name,rows] of Object.entries({floats,entries})){
 csv(name,rows)
 json(name,rows)
}
