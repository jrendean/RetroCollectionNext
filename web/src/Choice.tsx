import {useState} from 'react'

type Props={
 label:string; value:string; values:string[]; change:(next:string)=>void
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
export function Choice({label,value,values,change,maxLength,empty='Choose…',required=false,allowNew=true}:Props){
 const [typing,type]=useState(false)
 let marker='__add__'
 while(values.includes(marker)||value===marker)marker+='_'
 const options=value&&!values.includes(value)?[value,...values]:values
 if(typing&&allowNew){
   return <div className="new-choice">
    <label>{'New '+label.toLowerCase()}<input autoFocus maxLength={maxLength} required={required}
      value={value} onChange={e=>change(e.target.value)}/></label>
    <button className="text" type="button" onClick={()=>type(false)}>Show list</button>
   </div>
 }
 return <label>{label}<select required={required} value={value} onChange={e=>{
   const next=e.target.value
   type(next===marker)
   change(next===marker?'':next)
 }}>
  <option value="">{empty}</option>
  {options.map(x=><option key={x} value={x}>{x}</option>)}
  {allowNew&&<option value={marker}>+ Add {label.toLowerCase()}…</option>}
 </select></label>
}

const suggestions:Record<string,string[]>={
 Architecture:['x86','x86-64','Motorola 68000','PowerPC','MOS 6502','Z80','ARM','MIPS','SPARC'],
 Tolerance:['±0.1%','±0.5%','±1%','±2%','±5%','±10%','±20%'],
 Power:['1/8 W','1/4 W','1/2 W','1 W','2 W','5 W'],
 Voltage:['5 V','6.3 V','10 V','16 V','25 V','35 V','50 V','63 V','100 V','250 V','400 V'],
 Technology:['FPM','EDO','SDRAM','DDR','DDR2','DDR3','DDR4','DDR5','RDRAM'],
 'Video output':['RF','Composite','S-Video','RGB','Component','VGA','HDMI'],
 'Memory type':['DRAM','VRAM','SGRAM','SDRAM','DDR','GDDR','GDDR2','GDDR3','GDDR5'],
 Socket:['Socket 3','Socket 5','Socket 7','Super Socket 7','Slot 1','Socket 370','Socket A','Socket 478','PGA','LGA','BGA','PLCC'],
 Bus:['ISA','EISA','VLB','MCA','PCI','AGP','PCI Express','NuBus','Zorro II','Zorro III'],
 Interface:['ATA / IDE','SCSI','SATA','MFM','RLL','Floppy','USB','Serial','Parallel','PS/2','ADB'],
 'Form factor':['AT','Baby AT','ATX','MicroATX','Mini-ITX','LPX','NLX','3.5 in','5.25 in','2.5 in'],
 Package:['Axial','Radial','DIP','SOIC','PLCC','QFP','TO-92','TO-220','0402','0603','0805','1206'],
 Region:['NTSC-U','NTSC-J','PAL','Region free'],
 Polarity:['Polarized','Non-polarized'],
 'Module type':['SIMM','DIMM','SO-DIMM','RIMM','SIPP'],
 Parity:['Yes','No'],ECC:['Yes','No'], 'Boot ROM':['Yes','No'],
 Completeness:['Loose','Boxed','Complete in box','Sealed','Missing manual'],
 Language:['English','French','German','Italian','Japanese','Spanish'],
 Media:['Cartridge','CD-ROM','DVD-ROM','Floppy disk','Cassette','ROM'],
 Mount:['Through-hole','Surface mount','Panel mount']
}

export function specOptions(field:string,type:string,previous:string[]){
 const name=field==='CPU socket'?'Socket':field
 const presets=Object.hasOwn(suggestions,name)?suggestions[name]:[]
 const extra=field==='Type'&&type==='Capacitor'?['Ceramic','Aluminum electrolytic','Tantalum','Film','Mica','Polymer']:[]
 const applicable=name==='Power'&&type!=='Resistor'?[]:presets
 return choices([...applicable,...extra,...previous])
}
