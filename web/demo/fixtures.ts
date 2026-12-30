import type {Item} from '../src/catalog'
import {newItem} from '../src/groups'
import policy from '../src/collection-rules.json'

// Intentionally fictional. Stable identifiers make it possible to revisit a build after resetting.
type Example=[type:string,title:string,photo?:string,specs?:Record<string,string>]
const shelves:Record<string,Example[]>={
 PC:[
   ['Computer','Indigo 486 DX2','tower',{'Chassis':'Mini tower',Firmware:'Mosaic 1.4','Operating system':'DOS 6.22'}],
   ['Motherboard','Crosswind 430TX','board',{'Form factor':'ATX',Chipset:'430TX','CPU socket':'Socket 7'}],
   ['CPU','Mercury MMX 200','cpu',{Socket:'Socket 7','Clock (MHz)':'200',Architecture:'x86'}],
   ['Sound card','Unidentified ISA card','sound',{Bus:'ISA'}],
   ['Video card','Aster V64 PCI','video',{Bus:'PCI','Installed memory (MB)':'4',Outputs:'VGA'}],
   ['Hard drive','Atlas SCSI 2.1 GB','drive',{Interface:'SCSI',Capacity:'2.1 GB',RPM:'5400'}],
   ['Memory','Orion 16 MB SIMM','memory',{'Module type':'SIMM',Technology:'EDO',Pins:'72','Capacity (MB)':'16'}],
   ['Motherboard','Pioneer 486 VLB','board',{'Form factor':'AT',Chipset:'SiS 496','CPU socket':'Socket 3'}],
   ['Hard drive','Northstar IDE 540 MB','drive',{Interface:'IDE',Capacity:'540 MB',RPM:'4500'}],
   ['Memory','Orion 16 MB SIMM','memory',{'Module type':'SIMM',Technology:'EDO',Pins:'72','Capacity (MB)':'16'}],
   ['CPU','Indigo DX2 66','cpu',{Socket:'Socket 3','Clock (MHz)':'66'}],
   ['Sound card','FM Studio 16','sound',{Bus:'ISA','FM synthesis':'OPL3'}],
   ['Video card','Comet VLB','video',{Bus:'VLB',Outputs:'VGA'}],
   ['Controller','Dual-channel IDE',undefined,{Bus:'ISA',Ports:'2 × IDE'}],
   ['Optical drive','8× tray loader',undefined,{Interface:'ATAPI','Read speed':'8×'}],
   ['CPU','Sprint 386 SX','cpu',{Socket:'Soldered','Clock (MHz)':'25'}]
 ],
 Apple:[
   ['Laptop','Graphite 140','laptop',{Processor:'68030',RAM:'8 MB',Storage:'80 MB'}],
   ['Computer','Orchard II Plus','home',{Chassis:'Keyboard computer',CPU:'6502',RAM:'48 KB'}],
   ['Mouse','One-button mouse',undefined,{Interface:'ADB'}]
 ],
 Amiga:[
   ['Computer','Studio 500','home',{CPU:'68000',RAM:'1 MB'}],
   ['Hard drive','Sidecar SCSI','drive',{Interface:'SCSI',Capacity:'120 MB'}]
 ],
 Commodore:[
   ['Computer','Workshop 64','home',{CPU:'6510',RAM:'64 KB'}],
   ['Floppy drive','External 5¼-inch drive',undefined,{Interface:'Serial'}]
 ],
 [policy.games]:[
   ['Console','Violet 16','console',{Region:'NTSC','Video output':'Composite'}],
   ['Game cartridge','Star Harbor','game',{Platform:'Violet 16',Region:'NTSC','Release year':'1994'}],
   ['Game controller','Violet gamepad',undefined,{Platform:'Violet 16',Connection:'Wired'}]
 ],
 [policy.components]:[
   ['Capacitor','Radial 470 µF · 25 V','capacitors',{Capacitance:'470 µF',Voltage:'25 V',Type:'Aluminum electrolytic'}],
   ['Resistor','10 kΩ metal film',undefined,{Resistance:'10 kΩ',Tolerance:'1%'}],
   ['IC','Quad NAND gate',undefined,{Function:'Logic',Package:'DIP-14'}],
   ['Connector','40-pin header',undefined,{Positions:'40',Pitch:'2.54 mm'}]
 ]
}

export function sampleCatalog(){
 const items:Item[]=[]
 for(const [collection,examples] of Object.entries(shelves)){
   for(const [itemType,title,photo,specs] of examples){
     const index=items.length
     const item=newItem(collection)
     item.id='RC-'+String(1001+index)
     item.createdUtc=new Date(Date.UTC(2025,8,26-index)).toISOString()
     item.itemType=itemType
     item.version=item.photoVersion=crypto.randomUUID()
     item.ownership='Owned'
     item.photos=photo?['/hardware/'+photo+'.jpg']:[]
     item.location=collection===policy.components?'Parts drawer':'Shelf '+String.fromCharCode(65+index%4)
     Object.assign(item.details,{title,condition:'Working',model:title,manufacturer:'Northstar Labs',
       quantity:collection===policy.components?12+index:1,specs:specs??{}})
     items.push(item)
   }
 }
 const [tower,board,cpu,sound,,disk,ram,installed,,,processor]=items
 tower.location='Workbench'
 tower.notes='The CMOS battery was replaced. Test the clock after a cold start.'
 board.notes='Ready for a new build. Includes the processor and memory.'
 sound.details.reviewReason='Check the markings on the audio chip and verify the jumper settings.'
 sound.details.condition=policy.conditions[0]
 sound.details.manufacturer=''
 sound.details.model=''
 function attach(d:Item,host:Item,slot:string){
   d.parentId=host.id;d.slot=slot;d.location=''
 }
 attach(cpu,board,'Socket 7')
 attach(ram,board,'Bank 0')
 attach(installed,tower,'Tray')
 attach(processor,installed,'Socket 3')
 attach(disk,tower,'Bay 1')
 items[9].notes='Second module from the same set.'
 items[12].details.listedOn='2025-09-28'
 items.at(-1)!.details.quantity=0
 items.at(-2)!.ownership='Retired'
 items.at(-2)!.statusDate='2025-09-29'
 return items
}
