import {useState} from 'react'
import {Choice,choices,useOptions} from './Choice'

import {board,layouts,processorFields,emptyRow,type Line,memoryUnits,writeLines,readLines} from './boardValues'

type Props={field:string;value:string;values:string[];change:(v:string)=>void}
function Counted({field,value,values,change}:Props){
 const [rows,update]=useState(()=>readLines(field,value))
 const ram=field==='RAM'
 const unit=ram?'module':field==='RAM sockets'?'socket':'slot'
 const heading=ram?'Installed RAM':field
 function save(next:Line[]){
   update(next)
   change(writeLines(field,next))
 }
 if(!rows)return <section className="layout-block">
   <h3>{heading}</h3>
   <p>Saved text · kept as entered</p>
   <textarea aria-label={field+' original text'} maxLength={300} value={value} onChange={e=>change(e.target.value)}/>
   <button type="button" className="text" onClick={()=>save([emptyRow()])}>Replace text with rows</button>
 </section>
 const example=ram?'1 × 72-pin SIMM · 16 MB':field==='RAM sockets'?'4 × 30-pin SIMM':'4 × 16-bit ISA'
 return <section className="layout-block" aria-label={heading}>
   <div className="spread"><h3>{heading}</h3><button type="button" className="text"
     disabled={rows.length>=16} onClick={()=>save([...rows,emptyRow()])}>+ Add {unit}</button></div>
   {value.length>300&&<p role="alert">Shorten the types or split extra details into a separate specification. This field holds 300 characters.</p>}
   {ram&&<p>Enter the capacity of each module, not the combined total.</p>}
   {!rows.length&&<small>Example: {example}</small>}
   {rows.map((entry,i)=>{
     const patch=(values:Partial<Line>)=>save(rows.map((row,n)=>n===i?{...entry,...values}:row))
     return <div className={'layout-line'+(ram?' installed-memory':'')} key={i}>
       <label>Count<input type="number" aria-label={heading+' count '+(i+1)} required min={1} max={999} step={1}
         value={entry.count} onChange={e=>patch({count:e.target.value})}/></label>
       <Choice label={heading+' type '+(i+1)} required maxLength={100} value={entry.type} values={values}
         change={type=>patch({type})}/>
       {ram&&<div className="module-size">
         <label>Per module<input aria-label={'RAM size '+(i+1)} required type="number" min="0.001" max={9999999} step="0.001"
            value={entry.size} onChange={e=>patch({size:e.target.value})}/></label>
         <label>Unit<select aria-label={'RAM unit '+(i+1)} value={entry.unit} onChange={e=>patch({unit:e.target.value})}>
           {memoryUnits.map(u=><option key={u}>{u}</option>)}
         </select></label>
       </div>}
       <button type="button" className="text" aria-label={'Remove '+heading+' row '+(i+1)} onClick={()=>save(rows.filter((_,n)=>n!==i))}>Remove</button>
     </div>
   })}
   {ram&&rows.length>0&&rows.every(r=>r.size&&r.count&&r.type)&&<p role="status">Installed total · {capacity(rows)}</p>}
 </section>
}

function capacity(rows:Line[]){
 let amount=rows.reduce((total,r)=>total+Number(r.count)*Number(r.size)*1024**memoryUnits.indexOf(r.unit),0)
 let i=0
 while(i<2&&amount>=1024){amount/=1024;i++}
 return +amount.toFixed(3)+' '+memoryUnits[i]
}

type Specs=Record<string,string>
export function BoardEditor({specs,edit}:{specs:Specs;edit:(s:Specs)=>void}){
 const options=useOptions()
 function write(field:string,value:string){
   const copy={...specs,[field]:value}
   if(field==='RAM sockets'&&!Object.hasOwn(specs,field))delete copy['Memory banks']
   if(field==='Processor family'&&!Object.hasOwn(specs,field))delete copy['CPU family']
   if(!value)delete copy[field]
   edit(copy)
 }
 const memory=options('spec',board,'RAM sockets')
 return <div className="board-editor">
   <section className="processor-fields"><h3>Processor</h3>
     <div className="fields">{processorFields.map(field=><Choice key={field}
       label={field} values={options('spec',board,field)} maxLength={300}
       value={specs[field]??(field==='Processor family'?specs['CPU family']:'')??''} change={v=>write(field,v)}/>)}</div>
   </section>
   {layouts.map(field=><Counted key={field} field={field}
     value={specs[field]??(field==='RAM sockets'?specs['Memory banks']:'')??''}
     values={choices((field==='Expansion slots'?options('spec',board,field):[...memory,...(readLines('RAM sockets',specs['RAM sockets']??specs['Memory banks']??'')??[]).map(row=>row.type)]).filter(x=>x.length<=100&&!x.includes(' × ')&&!x.includes('·')))}
     change={v=>write(field,v)}/>)}
 </div>
}
