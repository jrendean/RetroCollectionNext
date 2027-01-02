import {layouts,readLines} from './boardValues'

type Values=Record<string,string>
const normalize=(text:string)=>text.normalize('NFC').replace(/\s+/g,' ').trim().toLowerCase()

function comparable(key:string,value:string){
 const field=key.replace(/^spec:/,'')
 if(layouts.includes(field)){
   const rows=readLines(field,value)
   if(rows?.length)return JSON.stringify(rows.map(row=>[row.count,normalize(row.type),Number(row.size),row.unit]))
 }
 return normalize(value)
}

// Look up the saved spelling before comparing so an AI suggestion can't create a
// second field that differs only by capitalization. Re-evaluate as the form changes.
export function difference(values:Values,key:string,proposed:string){
 const field=Object.keys(values).find(k=>normalize(k)===normalize(key))??key
 const current=Object.hasOwn(values,field)?values[field]:''
 if(!proposed.trim()||comparable(field,current)===comparable(field,proposed))return
 return {field,current,value:proposed}
}

export function newReference(sources:string,url:string){
 return !sources.split('\n').some(line=>line.trim()===url.trim())
}
