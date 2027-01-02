import {type Item,initialCondition} from './catalog'
import policy from './collection-rules.json'

export const collections=[...policy.computers,policy.games,policy.components]
const key=(name:string)=>name.trim().toLowerCase()
const destinations=new Map<string,string[]>()
for(const [types,targets] of [
 [policy.computerTypes,policy.computers],
 [policy.gameTypes,[policy.games]],
 [policy.componentTypes,[policy.components]]
]){
 for(const type of types)destinations.set(key(type),targets)
}

destinations.set(key('Laptop'),policy.laptopCollections)

export function fitsCollection(type:string,collection:string){
 const allowed=destinations.get(key(type))
 if(!allowed||!collection.trim())return true
 return allowed.some(c=>key(c)===key(collection))||
        (allowed===policy.computers&&!collections.some(c=>key(c)===key(collection)))
}

const systemParts=new Set(policy.systemParts.map(key))

export function systemPart(collection:string,part:Item){
 return key(collection)===key(part.collection)&&fitsCollection('Computer',collection)&&systemParts.has(key(part.itemType))
}

export function availablePart(collection:string,part:Item){
 return !part.parentId&&!part.details.listedOn&&part.details.quantity===1&&systemPart(collection,part)
}

export function collectionsFor(type:string,all:string[]){
 return all.filter(c=>fitsCollection(type,c))
}

export function builtInTypes(collection:string){
 return [...policy.computerTypes,...policy.gameTypes,...policy.componentTypes]
   .filter(t=>fitsCollection(t,collection))
}

export function preferredGroup(type:string,current:string){
 if(current && fitsCollection(type,current))return current
 return destinations.get(key(type))?.[0]??current
}
export function groupsOf(items:Item[]){
 const groups=new Map<string,string>()
 for(const name of [...collections,...items.map(i=>i.collection)]){
    const k=key(name)
    if(!groups.has(k))groups.set(k,name)
 }
 return [...groups.values()]
}
export function newItem(collection:string):Item{
 return {
    id:'',collection,createdUtc:'',itemType:'',parentId:null,slot:null,notes:'',location:'',
    photos:[],photoVersion:'',inInventory:true,version:'',
    details:{title:'',manufacturer:'',model:'',partNumber:'',revision:'',serial:'',condition:initialCondition,
      description:'',sources:'',quantity:1,specs:{}}
 }
}
