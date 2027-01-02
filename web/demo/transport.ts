import {copySpecs,modelSpecs,installed} from '../src/laptop'
import {matchesOption,replaceOption,specValues,typeList,board as motherboard} from '../src/boardValues'
import initialLists from '../../server/Database/dropdowns.seed.json'
import type {DropdownValue} from '../src/Choice'
import {type Item,type Profile,type SharedModel,active,ancestors,nameOf,isComponent} from '../src/catalog'
import {newItem,availablePart,systemPart,fitsCollection} from '../src/groups'
import {sampleCatalog} from './fixtures'
import {picture} from './picture'

export const preview=true
export async function downloadBoard(_slug:string):Promise<string>{
  throw Error('The demo uses sample board specifications.')
}
const key='retro-demo'
const actor='Demo collector'
const stamp=()=>new Date().toISOString()
const version=()=>crypto.randomUUID()
type Entry={createdUtc:string;description:string;actor:string}
type RecordLog={events:Entry[];simulated:number;lastAppliedUtc?:string}
type Catalog={dropdowns:DropdownValue[];items:Item[];logs:Record<string,RecordLog>;models:SharedModel[];lookups:number}

function catalogs():Catalog{
  const saved=sessionStorage.getItem(key)

  const catalog:Catalog={dropdowns:initialLists.flatMap(group=>group.values.map(value=>({
    kind:group.kind as DropdownValue['kind'],itemType:group.itemType,field:group.field,value,version:version()
  }))),items:sampleCatalog(),logs:{},models:[],lookups:0}
  if(saved){
    const old:Catalog=JSON.parse(saved)
    if(old.dropdowns){
      if(!old.dropdowns.some(v=>v.kind==='condition'))old.dropdowns.push(...catalog.dropdowns.filter(v=>v.kind==='condition'))
      return old
    }
  }
  learn(catalog)
  save(catalog)
  return catalog
}

function ensure(test:unknown,message='Choose a valid part.'):asserts test{
  if(!test)throw Error(message)
}

function record(db:Catalog,id:string){
  const found=db.items.find(d=>d.id===id)
  ensure(found,'This item is no longer available. Refresh the catalog.')
  return found
}

function history(db:Catalog,row:Item){
  return db.logs[row.id]??={events:[{createdUtc:row.createdUtc,actor,description:'Added to inventory.'}],simulated:0}
}

function log(db:Catalog,row:Item,description:string){
  history(db,row).events.unshift({createdUtc:stamp(),actor,description})
}

function touch(db:Catalog,row:Item,text:string){
  row.version=version()
  log(db,row,text)
}

const children=(db:Catalog,host:Item)=>db.items.filter(x=>ancestors(x,db.items).some(a=>a.id===host.id))
const assembly=(db:Catalog,root:Item)=>[root,...children(db,root)]
const board=(p:Item)=>p.itemType.trim().toLowerCase()==='motherboard'
const oneBoard=(parts:Item[])=>ensure(parts.filter(board).length<=1,'Only one motherboard can be installed in a computer.')

function move(db:Catalog,item:Item,parent:string|null,location:string,slot:string){
  const host=parent?record(db,parent):undefined
  ensure(active(item)&&item.details.quantity===1&&!item.details.listedOn,'Select one available, unlisted part.')
  if(host){
    ensure(!item.parentId&&active(host)&&!host.details.listedOn&&host.details.quantity===1,'Remove the part first or choose another destination.')
    const path=[host,...ancestors(host,db.items)]
    ensure(!path.includes(item),'An item cannot be installed in itself.')
    const computer=path.find(p=>p.itemType==='Computer')
    if(computer){
      ensure(computer!==host||systemPart(computer.collection,item),'Choose hardware from the same collection.')
      oneBoard([...assembly(db,computer),...assembly(db,item)])
    }
    ensure(!slot||!db.items.some(x=>x.parentId===host.id&&x.slot?.toLowerCase()===slot.toLowerCase()),'This slot is already occupied.')
    touch(db,host,'Installed '+nameOf(item)+'.')
  }else{
    ensure(item.parentId,'Part already removed.')
    const prior=record(db,item.parentId)
    touch(db,prior,'Removed '+nameOf(item)+'.')
  }
  item.parentId=parent||null
  item.slot=host?slot||null:null
  item.location=host?'':location
  touch(db,item,host?'Installed in '+nameOf(host)+'.':'Removed to '+(location||'storage')+'.')
}

function create(db:Catalog,collection:string,itemType:string,location:string){
  ensure(itemType.trim()&&collection.trim()&&fitsCollection(itemType,collection),'Choose a type for this collection.')
  const d=newItem(collection)
  d.createdUtc=stamp()
  d.id='RC-'+(1001+db.items.length)
  d.itemType=itemType
  d.ownership='Owned'
  d.location=location
  d.version=version()
  d.photoVersion=version()
  db.items.unshift(d)
  return d
}

function shared(d:Profile,type:string,current:Profile['specs']={}){
  const {manufacturer,model,partNumber,revision,description,specs,sources}=d
  return {manufacturer,model,partNumber,revision,description,specs:copySpecs(type,specs,current),sources}
}

function models(db:Catalog){
  return db.models.map(m=>({...m,details:{...m.details,specs:modelSpecs(m.itemType,m.details.specs)},copies:db.items.filter(d=>d.modelId===m.id).length}))
}

function link(db:Catalog,d:Item,id:string|null,update=false){
  const before=db.models.find(m=>m.id===d.modelId)
  if(before&&before.id!==id)before.version=version()
  d.modelId=id
  if(!id)return
  const model=db.models.find(m=>m.id===id&&m.itemType===d.itemType)
  ensure(model,'Choose a compatible shared model.')
  if(before!==model||update)model.version=version()
  if(update){
    Object.assign(model.details,shared(d.details,d.itemType))
    for(const other of db.items.filter(i=>i!==d&&i.modelId===id)){
      Object.assign(other.details,shared(d.details,d.itemType,other.details.specs))
      touch(db,other,'Updated shared specifications.')
    }
  }else Object.assign(d.details,shared(model.details,d.itemType,d.details.specs))
}

async function photos(d:Item,data:FormData){
  const removed=data.getAll('remove')
  const keep=d.photos.filter(p=>!removed.includes(p.split('/').pop()!))
  const additions=data.getAll('photos').filter(f=>f instanceof File)
  ensure(keep.length+additions.length<=8,'Use up to eight photos per item.')
  for(const shot of additions)keep.push(await picture(shot))
  const primary=Number(data.get('primary')??0)
  ensure(!primary||(Number.isSafeInteger(primary)&&primary>0&&primary<keep.length),'Choose a saved photo.')
  if(primary)keep.unshift(...keep.splice(primary,1))
  if(keep[0]!==d.photos[0])d.thumbnail=keep[0]?await picture(keep[0],384):undefined
  d.photos=keep
  d.photoVersion=version()
}

function transition(db:Catalog,d:Item,body:{action:string;date:string;note:string;parts:Record<string,string>}){
  const {action,date,note}=body
  ensure(!d.parentId,'Detach the part before changing its status.')
  const nested=children(db,d)
  ensure(nested.every(c=>body.parts[c.id]===c.version),'Installed parts changed. Refresh first.')
  const today=date||stamp().slice(0,10)
  for(const row of [d,...nested]){
    switch(action){
      case 'List':row.details.listedOn=today;break
      case 'Unlist':delete row.details.listedOn;break
      case 'Trash':row.trashedUtc=stamp();break
      case 'Restore':row.trashedUtc=null;break
      case 'Sold':case 'Retired':case 'Loaned':case 'Owned':
        row.ownership=action
        row.statusDate=today
        delete row.details.listedOn
        break
      default:throw Error('Unknown inventory action.')
    }
    touch(db,row,action+(note?' · '+note:''))
  }
}

// This adapter implements the browser's request contract without a network fallback.
// A fresh snapshot per operation also keeps failed saves from leaking into the next read.
type Payload={
  version:string;expectedCopies:number
  optionVersion?:string;
  title:string;location:string;collection:string;itemType:string;notes:string;details:Profile
  components:Record<string,string>;parent:string|null;slot:string;text:string
  shared?:{id:string|null;updateCopies?:boolean};acceptedRuns?:string[]
  kind:string;field:string;value:string;replacement:string;versions:Record<string,string>
} & Parameters<typeof transition>[2]

function learn(db:Catalog){
  function add(kind:DropdownValue['kind'],value:string,itemType='',field=''){
    if(!value.trim()||db.dropdowns.some(o=>o.kind===kind&&o.itemType===itemType&&o.field===field&&o.value.toLowerCase()===value.trim().toLowerCase()))return
    db.dropdowns.push({kind,itemType,field,value:value.trim(),version:version()})
  }
  for(const row of db.items.filter(active)){
    add('location',row.location)
    add('manufacturer',row.details.manufacturer)
    for(const [key,value] of Object.entries(row.details.specs)){
      for(const option of specValues(row.itemType,key,value))add('spec',option,row.itemType,row.itemType===motherboard?typeList(key):key)
    }
  }
}
function save(db:Catalog){
  try{sessionStorage.setItem(key,JSON.stringify(db))}
  catch{throw Error('This tab is out of demo space. Remove some photos or reset the demo.')}
}

function simulate(db:Catalog,op:string,item?:Item){
  const feature={provider:'Simulation',enabled:true,model:'Sample lookup',count:db.lookups,daily:15,search:true}
  if(!op)return feature
  if(op==='quote')return {ticket:version(),estimate:0}
  ensure(op==='check'&&db.lookups<feature.daily,'Reset the demo for more simulated research.')
  db.lookups++
  if(item)history(db,item).simulated++
  const audio=item?.itemType==='Sound card'
  return {inputTokens:0,outputTokens:0,searchRequests:0,sources:[],suggestions:[
    {field:'manufacturer',value:audio?'Meridian Audio':'Workshop Labs',confidence:'High',evidence:'Fictional example using sample board markings.'},
    {field:'model',value:audio?'Wave Studio 16':'Reference 2000',confidence:'Medium',evidence:'Illustrative result only. Verify before saving.'},
    ...(audio?[{field:'spec:FM synthesis',value:'OPL3',confidence:'Medium',evidence:'Simulated identification of an FM synthesizer.'}]:[])
  ]}
}

async function handle(db:Catalog,path:string,op:RequestInit){
  const [route,id,action='',sub]=path.split('/')
  const method=op.method??'GET'
  const data=op.body instanceof FormData?op.body:new FormData()
  const field=(key:string)=>String(data.get(key)??'').trim()
  const body:Payload=typeof op.body==='string'?JSON.parse(op.body):{}
  if(path==='access')return {local:true,canExport:false}
  if(path==='boards/lookup')return {source:'Sample board',fields:{'RAM sockets':'4 × 30-pin SIMM\n2 × 72-pin SIMM','Expansion slots':'3 × 16-bit ISA','CPU socket':'Socket 7'}}
  if(path==='models')return models(db)
  if(route==='models'&&id){
    const model=db.models.find(m=>m.id===id)
    const copies=db.items.filter(row=>row.modelId===id)
    ensure(model&&model.version===body.version&&body.expectedCopies===copies.length,'Refresh the shared model before saving.')
    if(method==='DELETE'){
      for(const row of copies){
        row.modelId=null
        touch(db,row,'Shared model deleted. Kept this copy and its specifications.')
      }
      db.models=db.models.filter(m=>m!==model)
    }else{
      ensure(method==='PUT'&&body.details.model.trim(),'Enter the model name.')
      model.version=version()
      Object.assign(model.details,shared(body.details,model.itemType))
      for(const row of copies){
        Object.assign(row.details,shared(model.details,row.itemType,row.details.specs))
        touch(db,row,'Updated shared model from the model library.')
      }
    }
    return {copies:copies.length}
  }
  if(path==='choices'&&method==='GET')return db.dropdowns.sort((a,b)=>a.value.localeCompare(b.value))
  if(path==='choices'&&method==='POST'){
    const entries=db.dropdowns.filter(x=>x.kind===body.kind&&x.field===body.field&&x.itemType===body.itemType)
    const old=entries.find(x=>x.value===body.value)
    const target=entries.find(x=>x.value.toLowerCase()===body.replacement.toLowerCase())
    if(!body.value){
      ensure(!target,'That option already exists.')
      const {kind,itemType,field,replacement}=body
      db.dropdowns.push({kind:kind as DropdownValue['kind'],itemType,field,value:replacement,version:version()})
      return {count:0}
    }
    ensure(old&&old.version===body.optionVersion,'Refresh the choices before editing.')
    if(body.kind==='condition'&&!body.replacement)ensure(entries.length>1&&!Object.keys(body.versions).length,'Merge an in-use condition into another one.')
    if(!body.replacement||target&&old!==target)db.dropdowns=db.dropdowns.filter(x=>x!==old)
    else {old.value=body.replacement;old.version=version()}
    const rows=db.items.filter(d=>{
      if(!active(d)||body.kind==='condition'&&isComponent(d.collection))return false
      const current=body.kind==='condition'?d.details.condition:body.kind==='location'?d.location:body.kind==='manufacturer'?d.details.manufacturer:
        d.itemType===body.itemType?d.details.specs[body.field]:undefined
      if(body.kind==='spec'&&d.itemType===body.itemType&&matchesOption(d.itemType,d.details.specs,body.field,body.value))return true
      return current?.trim().toLowerCase()===body.value.toLowerCase()
    })
    ensure(rows.length===Object.keys(body.versions).length&&rows.every(d=>body.versions[d.id]===d.version),
      'Items changed. Refresh before saving.')
    for(const d of rows){
      if(body.kind==='condition')d.details.condition=body.replacement
      else if(body.kind==='location')d.location=body.replacement
      else{
        if(body.kind==='manufacturer')d.details.manufacturer=body.replacement
        else if(matchesOption(d.itemType,d.details.specs,body.field,body.value))
          replaceOption(d.details.specs,body.field,body.value,body.replacement)
        else if(body.replacement)d.details.specs[body.field]=body.replacement
        else delete d.details.specs[body.field]
        if(d.modelId&&!installed(d.itemType,body.field)){
          ensure(!db.items.some(other=>other.modelId===d.modelId&&!active(other)),'Restore archived copies first.')
          const model=db.models.find(m=>m.id===d.modelId)
          ensure(model,'Refresh the shared model.')
          model.version=version()
          Object.assign(model.details,shared(d.details,d.itemType))
        }
      }
      touch(db,d,'Updated '+(body.field||body.kind)+' from '+body.value+' to '+(body.replacement||'blank')+'.')
    }
    return {count:rows.length}
  }
  if(path==='archive')return db.items.filter(i=>!active(i))
  if(route==='research')return simulate(db,id)
  if(path==='systems'){
    const parts=Object.entries(body.components).map(([key,expected])=>{
      const part=record(db,key)
      ensure(active(part)&&availablePart(body.collection,part)&&expected===part.version,'Select available hardware from the same collection.')
      return part
    })
    ensure(body.title.trim()&&parts.length>0&&parts.length<=100,'Name the system and choose its parts.')
    oneBoard(parts.flatMap(d=>assembly(db,d)))
    const system=create(db,body.collection,'Computer',body.location)
    system.details.title=body.title
    for(const d of parts)move(db,d,system.id,'','')
    return system
  }
  ensure(route==='items','This action is unavailable in the demo.')
  if(!id){
    if(method==='GET')return db.items.filter(active)
    const d=create(db,field('collection'),field('itemType'),field('location'))
    d.notes=field('notes')
    d.details=JSON.parse(field('details'))
    link(db,d,field('sharedId')||null)
    if(data.has('acceptedRuns'))history(db,d).lastAppliedUtc=stamp()
    await photos(d,data)
    return d
  }
  const d=record(db,id)
  const logbook=history(db,d)
  const last=logbook.events[0]
  if(action==='research')return simulate(db,sub,d)
  if(method==='GET'){
    if(action==='history')return logbook.events
    if(action==='metadata')return {createdUtc:d.createdUtc,createdBy:actor,modifiedUtc:last.createdUtc,modifiedBy:actor,
      simulated:logbook.simulated,completed:0,failed:0,lastAppliedUtc:logbook.lastAppliedUtc}
    if(!action)return d
    throw Error('Unsupported demo request.')
  }
  if(action==='photos'){
    ensure(field('version')===d.photoVersion,'Photos changed. Refresh this item.')
    await photos(d,data)
    touch(db,d,'Updated photos.')
    return d
  }
  ensure(new Headers(op.headers).get('If-Match')==='"'+d.version+'"','The item changed. Refresh the catalog.')
  switch(action){
    case 'move':move(db,d,body.parent,body.location,body.slot.trim());break
    case 'history':log(db,d,body.text);break
    case 'state':transition(db,d,body);break
    case 'model':{
      const profile=newItem(d.collection).details
      Object.assign(profile,shared(d.details,d.itemType))
      const model={id:version(),version:version(),details:profile,itemType:d.itemType,copies:1}
      db.models.push(model)
      link(db,d,model.id)
      touch(db,d,'Created a shared model.')
      break
    }
    case '':{
      const {collection,itemType,notes,details,location}=body
      ensure(method==='PUT'&&fitsCollection(itemType,collection),'Check the item type.')
      ensure(details.quantity===1||(!d.parentId&&!db.items.some(p=>p.parentId===d.id)),'Track installed components individually.')
      ensure(details.quantity>=(isComponent(collection)?0:1),'Check quantity.')
      Object.assign(d,{collection,itemType,location,notes,details})
      const host=[d,...ancestors(d,db.items)].find(x=>x.itemType==='Computer')
      if(host)oneBoard(assembly(db,host))
      if(body.shared)link(db,d,body.shared.id,body.shared.updateCopies)
      if(body.acceptedRuns?.length)logbook.lastAppliedUtc=stamp()
      touch(db,d,'Updated details.')
      break
    }
    default:throw Error('Unsupported demo action.')
  }
  return d
}

export async function dispatch(path:string,options:RequestInit){
  const db=catalogs()
  const result=await handle(db,path,options)
  if(options.method&&options.method!=='GET'){
    learn(db)
    save(db)
  }
  return Response.json(result)
}
export const thumbnail=(src:string)=>src
