import {request} from './media'

export type Profile={
  reviewReason?:string; listedOn?:string
  title:string; manufacturer:string; model:string; partNumber:string; revision:string; serial:string
  condition:string; description:string; sources:string; quantity:number; specs:Record<string,string>
}
export type SharedModel={id:string;itemType:string;version:string;copies:number;details:Profile}
export type Ownership='Owned'|'Loaned'|'Sold'|'Retired'
export type Item={
  modelId?:string|null;ownership?:Ownership;statusDate?:string|null;trashedUtc?:string|null
  id:string; collection:string; createdUtc:string; photos:string[]; thumbnail?:string; photoVersion:string; inInventory:boolean
  itemType:string; location:string; notes:string; details:Profile; version:string; parentId:string|null;slot:string|null
}
import policy from './collection-rules.json'
export const initialCondition='Untested'
const filters=new Set(['Needs review','Listed for sale','Out of stock','Loose','Installed','Assemblies'])
export const isComponent=(name:string)=>name.trim().toLowerCase()===policy.components.toLowerCase()
// Keep historical specifications on stored items, even when retired from data entry.
export function retiredSpec(type:string,field:string){
 return type.trim().toLowerCase()==='cpu'&&field.trim().toLowerCase()==='sspec'
}

export const attributes:Record<string,string[]>={
  Laptop:[
    'Stock Processor','Configured Processor',
    'Stock CPU Speed','Configured CPU Speed',
    'Stock RAM (built-in)','Configured RAM (built-in)',
    'Stock RAM (max)','Configured RAM (max)',
    'Stock HD','Configured HD',
    'Stock Optical','Configured Optical',
    'Stock Screen','Configured Screen',
    'Stock Resolution','Configured Resolution',
    'Stock Video','Configured Video',
    'Stock Internal Modem','Configured Internal Modem',
    'Stock OS (shipped)','Configured OS (shipped)',
    'Stock OS (max)','Configured OS (max)',
    'Battery','AC adapter'
  ],
  Computer:['Platform','Chassis','Power supply','Firmware','Operating system'],
  Motherboard:['Form factor','Chipset','Processor family','CPU socket','CPU','RAM sockets','RAM','Expansion slots','Power connectors','Battery','BIOS'],
  CPU:['Architecture','Socket','Clock (MHz)','Front-side bus (MHz)','L2 cache (KB)','Voltage (V)','Stepping'],
  Memory:['Module type','Capacity (MB)','Pins','Technology','Speed','Parity','ECC'],
  'Video card':['Bus','Chipset','Installed memory (MB)','Memory type','Data width (bits)','Outputs','BIOS'],
  'Sound card':['Bus','Chipset','FM synthesis','Ports','MIDI','Jumpers'],
  'Network card':['Bus','Controller','Connector','Speed (Mbps)','Boot ROM'],
  Drive:['Interface','Media','Capacity','Form factor','Speed','Firmware','Bezel color'],
  Controller:['Bus','Chipset','Ports','Supported drives'],
  'Power supply':['Form factor','Power (W)','Connectors','Input voltage'],
  Peripheral:['Interface','Connector','Power'],
  Console:['Region','Video output','Storage','Power supply'],
  'Game controller':['Platform','Connection','Color','Ports','Included parts'],
  'Console accessory':['Platform','Accessory type','Connector','Power supply','Color'],
  Game:['Platform','Region','Media','Language','Completeness'],
  IC:['Function','Package','Pins','Voltage','Date code'],
  Resistor:['Resistance','Tolerance','Power','Package'],
  Capacitor:['Capacitance','Voltage','Type','Polarity','Package']
}
Object.assign(attributes,{
 Computer:[...attributes.Computer,'CPU','RAM','Graphics','Storage','Expansion cards','Ports'],
 'Floppy drive':['Interface','Disk size','Density','Capacity','Jumpers','Bezel color'],
 'Hard drive':['Interface','Capacity','Form factor','RPM','Cylinders','Heads','Sectors','Firmware'],
 'Optical drive':['Interface','Media','Read speed','Write speed','Firmware','Region'],
 Monitor:['Display type','Screen size','Resolution','Refresh rate','Connectors'],
 Keyboard:['Layout','Interface','Switches','Key count','Language'],
 Mouse:['Interface','Sensor','Buttons','Resolution'],
 'Game console':['Region','Video output','Storage','Power supply','Controllers'],
 'Game cartridge':['Platform','Publisher','Region','Release year','Language','Completeness','Save type'],
 'Game disc':['Platform','Publisher','Region','Release year','Language','Completeness'],
 Transistor:['Polarity','Package','Pinout','Voltage','Current','Power'],
 Diode:['Type','Voltage','Current','Package','Polarity'],
 Connector:['Family','Positions','Pitch','Mount','Gender'],
 'Printed circuit board':['Board number','Function','Connectors','Chipset','Power'],
 Software:['Platform','Publisher','Version','Media','Release year','Language']
})
export const nameOf=(d:Item)=>d.details.title||[d.details.manufacturer,d.details.model].filter(Boolean).join(' ')||d.itemType||'Unidentified item'
export function modelName(m:SharedModel){
 return [m.details.manufacturer,m.details.model,m.details.revision,m.details.partNumber].filter(Boolean).join(' · ')
}
export const active=(i:Item)=>!i.trashedUtc&&(!i.ownership||i.ownership==='Owned')
export const endpoint=(d:Item)=>'items/'+d.id

export async function change<T>(d:Item,path:string,body:unknown,method='POST'):Promise<T>{
  const response=await request(endpoint(d)+path,{method,headers:{'Content-Type':'application/json','If-Match':'"'+d.version+'"'},body:JSON.stringify(body)})
  return response.status===204?undefined as T:response.json()
}

export function ancestors(item:Item,items:Item[]){
  const parents:Item[]=[]
  let parent=item.parentId
  const seen=new Set([item.id])
  while(parent&&!seen.has(parent)){
    const row=items.find(d=>d.id===parent)
    if(!row)break
    seen.add(row.id)
    parents.push(row)
    parent=row.parentId
  }
  return parents
}
export function whereabouts(d:Item,items:Item[]){
  const chain=ancestors(d,items)
  const group=chain.map(nameOf).reverse()
  return [(chain.at(-1)??d).location,...group,d.slot].filter(Boolean).join(' / ')
}

export function filterCatalog(items:Item[],term:string,group:string,type:string,state:string){
  const words=term.toLowerCase().trim().split(/\s+/)
  return items.filter(d=>{
    if(group&&d.collection!==group||type&&d.itemType!==type)return false
    if(state==='Needs review'&&!d.details.reviewReason||state==='Listed for sale'&&!d.details.listedOn||
       state==='Out of stock'&&d.details.quantity!==0)return false
    if(state==='Loose'&&d.parentId||state==='Installed'&&!d.parentId||
       state==='Assemblies'&&!items.some(i=>i.parentId===d.id))return false
    if(state&&!filters.has(state)&&(isComponent(d.collection)||d.details.condition!==state))return false
    if(!term.trim())return true
    const text=[d.id,d.collection,d.itemType,d.details.reviewReason&&'Needs review:',d.details.listedOn&&'Listed for sale',d.notes,whereabouts(d,items),...ancestors(d,items).map(p=>p.id),
        ...Object.values(d.details).filter(x=>typeof x==='string'),...Object.entries(d.details.specs).flat()].join(' ').toLowerCase()
    return words.every(w=>text.includes(w))
  })
}

export function download(items:Item[]){
  const data=JSON.stringify({format:'RetroCollection 1',exported:new Date(),items},null,2)
  const link=document.createElement('a')
  link.href=URL.createObjectURL(new Blob([data],{type:'application/json'}))
  link.download='retrocollection-items.json'
  link.click()
  setTimeout(()=>URL.revokeObjectURL(link.href),30000)
}
