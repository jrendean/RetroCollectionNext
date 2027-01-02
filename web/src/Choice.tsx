import {useState,createContext,useContext} from 'react'

type Props={
 label:string;caption?:string; value:string; values:string[]; change:(next:string)=>void
 maxLength:number; empty?:string; required?:boolean; allowNew?:boolean
}

export function choices(values:string[]){
 const unique=new Map<string,string>()
 for(const s of values){
   const v=s.trim()
   if(v&&!unique.has(v.toLowerCase()))unique.set(v.toLowerCase(),v)
 }
 return [...unique.values()].sort((a,b)=>a.localeCompare(b,undefined,{numeric:true}))
}

// The stored value is the option. A new value joins the next form's list only after Save.
export function Choice({label,caption=label,value,values,change,maxLength,empty='Choose…',required=false,allowNew=true}:Props){
 const [typing,type]=useState(false)
 let marker='__add__'
 while(values.includes(marker)||value===marker)marker+='_'
 const options=value&&!values.includes(value)?[value,...values]:values
 if(typing&&allowNew){
   return <div className="new-choice">
    <label>{'New '+caption.toLowerCase()}<input aria-label={'New '+label.toLowerCase()} autoFocus maxLength={maxLength} required={required}
      value={value} onChange={e=>change(e.target.value)}/></label>
    <button className="text" type="button" onClick={()=>type(false)}>Show list</button>
   </div>
 }
 return <label>{caption}<select aria-label={label} required={required} value={value} onChange={e=>{
   const next=e.target.value
   type(next===marker)
   change(next===marker?'':next)
 }}>
  <option value="">{empty}</option>
  {options.map(x=><option key={x} value={x}>{x}</option>)}
  {allowNew&&<option value={marker}>+ Add {label.toLowerCase()}…</option>}
 </select></label>
}

export type DropdownValue={kind:'spec'|'location'|'manufacturer'|'condition';itemType:string;field:string;value:string;version:string}
export const Dropdowns=createContext<DropdownValue[]>([])

export function useOptions(){
 const options=useContext(Dropdowns)
 return (kind:DropdownValue['kind'],itemType='',field='')=>options.filter(d=>
   d.kind===kind&&d.itemType===itemType&&d.field===field).map(d=>d.value)
}
