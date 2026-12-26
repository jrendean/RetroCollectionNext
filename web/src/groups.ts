import {type Item,conditions} from './catalog'
export const collections=['PC','Apple','Amiga','Commodore','Video games','Electronic components']
export function groupsOf(items:Item[]){
 const groups=new Map<string,string>()
 for(const name of [...collections,...items.map(i=>i.collection)]){
    const k=name.toLowerCase()
    if(!groups.has(k))groups.set(k,name)
 }
 return [...groups.values()]
}
export function newItem(collection:string):Item{
 return {
    id:'',collection:collection||'PC',createdUtc:'',itemType:'',parentId:null,slot:null,notes:'',location:'',
    photos:[],photoVersion:'',inInventory:true,version:'',
    details:{title:'',manufacturer:'',model:'',partNumber:'',revision:'',serial:'',condition:conditions[0],
      description:'',sources:'',quantity:1,specs:{}}
 }
}
