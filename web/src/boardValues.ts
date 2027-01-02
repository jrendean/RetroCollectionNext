export const processorFields=['Processor family','CPU socket','CPU']
export const layouts=['RAM sockets','RAM','Expansion slots']
export const board='Motherboard'
export const typeList=(field:string)=>field==='RAM'?'RAM sockets':field
export const memoryUnits=['KB','MB','GB']

export type Line={count:string;type:string;size:string;unit:string}
export const emptyRow=():Line=>({count:'1',type:'',size:'',unit:'MB'})

// One readable line per row keeps older ZIPs, JSON exports and model snapshots compatible.
export function readLines(field:string,value:string):Line[]|null{
 if(!value)return []
 const result:Line[]=[]
 for(const raw of value.split(/\n|\s+\/\s+(?=\d+\s*[×x]\s*)/i)){
   const match=/^([1-9]\d{0,2})\s*[×x]\s*(.*)$/i.exec(raw.trim())
   if(!match)return null
   const line={...emptyRow(),count:match[1],type:match[2].trim()}
   if(field==='RAM'){
      const size=/^(.*?)\s*(?:·|,|:|\s)\s*(\d+(?:\.\d+)?)\s*(KB|MB|GB)$/i.exec(line.type)
      const first=/^(\d+(?:\.\d+)?)\s*(KB|MB|GB)\s+(.+)$/i.exec(line.type)
      if(size)Object.assign(line,{type:size[1].trim(),size:size[2],unit:size[3].toUpperCase()})
      else if(first)Object.assign(line,{type:first[3].trim(),size:first[1],unit:first[2].toUpperCase()})
      else return null
   }
   if(!line.type||line.type.length>100||line.type.includes('·')||result.length>=16)return null
   result.push(line)
 }
 return result
}

export function writeLines(field:string,rows:Line[]){
 return rows.map(v=>v.count+' × '+v.type.trim()+(field==='RAM'?' · '+v.size+' '+v.unit:'')).join('\n')
}
export function specValues(type:string,key:string,value:string){
 if(type!==board||!layouts.includes(key))return [value]
 const rows=readLines(key,value)
 return rows?rows.map(r=>r.type):[value]
}
export function matchesOption(type:string,specs:Record<string,string>,key:string,value:string){
 if(type!==board||!layouts.includes(key))return false
 return Object.entries(specs).some(([field,raw])=>typeList(field)===key&&raw.includes(' × ')&&
   readLines(field,raw)?.some(row=>row.type.toLowerCase()===value.toLowerCase()))
}
export function replaceOption(specs:Record<string,string>,key:string,value:string,next:string){
 for(const [field,raw] of Object.entries(specs)){
   if(typeList(field)!==key||!raw.includes(' × '))continue
   const rows=readLines(field,raw)
   if(!rows)continue
   const updated=rows.map(r=>r.type.toLowerCase()===value.toLowerCase()?{...r,type:next}:r).filter(r=>r.type)
   if(!updated.length)delete specs[field]
   else specs[field]=writeLines(field,updated)
 }
}
