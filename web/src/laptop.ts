type Specs=Record<string,string>

// Leave existing keys intact, including labels from older spreadsheet imports.
function column(key:string){
 const prefix=/^(stock|configured)[ :–-]+(.+)$/i.exec(key)
 const suffix=/^(.+?)(?: *\( *(stock|configured)\)|[ :–-]+(stock|configured))$/i.exec(key)
 const side=(prefix?.[1]??suffix?.[2]??suffix?.[3])?.toLowerCase()
 return {name:(prefix?.[2]??suffix?.[1]??key).trim(),side}
}

export const installed=(type:string,key:string)=>type==='Laptop'&&column(key).side==='configured'
export function modelSpecs(type:string,specs:Specs){
 return Object.fromEntries(Object.entries(specs).filter(([k])=>!installed(type,k)))
}
export function copySpecs(type:string,stock:Specs,current:Specs){
 if(type!=='Laptop')return stock
 return {...modelSpecs(type,stock),...Object.fromEntries(Object.entries(current).filter(([key])=>installed(type,key)))}
}

export function visibleSpecs(type:string,specs:Specs){
 if(type!=='Laptop')return specs
 const {rows}=laptopPairs(Object.keys(specs),specs)
 const configured=Object.fromEntries(rows.filter(row=>specs[row.configured]).map(row=>[row.name,specs[row.configured]]))
 // Keep standalone specifications such as a battery part number and legacy-only values.
 const single=Object.entries(specs).filter(([key])=>{
   const {name,side}=column(key)
   if(side)return false
   const alias=Object.hasOwn(legacy,key.toLowerCase())?legacy[key.toLowerCase()]:name
   return !Object.keys(configured).some(k=>k.toLowerCase()===alias.toLowerCase())
 })
 return {...configured,...Object.fromEntries(single)}
}

const legacy:Record<string,string>={
 'ram':'RAM (built-in)',storage:'HD',display:'Screen',graphics:'Video',
 'optical drive':'Optical','operating system':'OS (shipped)'
}

// Build one comparison row per attribute. An old value keeps its original key.
// Never invent a second generic input just because an imported key has a different name.
export function laptopPairs(keys:string[],specs:Specs){
 const pairs=new Map<string,{name:string;stock?:string;configured?:string}>()
 for(const key of keys){
   const {name,side}=column(key)
   if(!side)continue
   const id=name.toLowerCase()
   const row=pairs.get(id)??{name}
   if(side==='configured')row.configured=key
   else row.stock=key
   pairs.set(id,row)
 }
 const extra:string[]=[]
 for(const key of keys){
   const {name,side}=column(key)
   if(side)continue
   const id=name.toLowerCase()
   const row=pairs.get(id)??pairs.get(Object.hasOwn(legacy,id)?legacy[id].toLowerCase():id)
   if(!row){extra.push(key);continue}
   if(!Object.hasOwn(specs,key))continue
   if(!row.stock||!specs[row.stock])row.stock=key
   else if(row.stock!==key)extra.push(key)
 }
 const rows=[...pairs.values()].map(r=>({name:r.name,stock:r.stock??'Stock '+r.name,configured:r.configured??'Configured '+r.name}))
 return {rows,extra}
}
