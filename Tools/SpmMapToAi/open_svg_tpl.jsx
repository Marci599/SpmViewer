#target illustrator
// open the generated SVG, save it as .ai (linked images stay linked), export checks
var base=File($.fileName).parent, LOG=[], t0=new Date().getTime();
function log(s){LOG.push(s+'  '+((new Date().getTime()-t0)/1000)+'s');}
var NAME='%NAME%';
app.userInteractionLevel=UserInteractionLevel.DONTDISPLAYALERTS;
try{
 for(var i=app.documents.length-1;i>=0;i--){ var d=app.documents[i]; if(d.name==NAME+'.ai'||d.name==NAME+'.svg'){ if(!d.saved && d.name==NAME+'.ai'){ var so0=new IllustratorSaveOptions(); so0.embedLinkedFiles=false; d.saveAs(new File(base.parent+'/'+NAME+'_elozo.ai'),so0); log('unsaved changes kept in '+NAME+'_elozo.ai'); } d.close(SaveOptions.DONOTSAVECHANGES); } }
 var doc=app.open(new File(base.parent+'/'+NAME+'.svg')); log('opened, layers '+doc.layers.length+' items '+doc.pageItems.length+' placed '+doc.placedItems.length+' raster '+doc.rasterItems.length);
 // names (SVG ids are n1, n2 ... ; the real names are in <name>_names.json)
 var nf=new File(base+'/'+NAME+'_names.json'); nf.encoding='UTF-8'; nf.open('r'); var NM=eval('('+nf.read()+')'); nf.close();
 var all=doc.pageItems, nr=0; for(var i=0;i<all.length;i++){ var it=all[i], k=it.name; if(k && NM.hasOwnProperty(k)){ it.name=NM[k]; nr++; } }
 // a clip-path becomes a clip group around the named group: give the clip group that name too
 var cg=[]; for(var i=0;i<all.length;i++){ var it=all[i]; if(it.typename=='GroupItem' && it.clipped && !it.name) cg.push(it); }
 for(var i=0;i<cg.length;i++){ var g=cg[i];
  for(var k=0;k<g.pageItems.length;k++){ var ch=g.pageItems[k]; if(ch.typename=='GroupItem' && ch.name && !ch.clipping){ g.name=ch.name; if(ch.opacity<100){ g.opacity=ch.opacity; ch.opacity=100; } break; } } }
 log('renamed '+nr+', clip groups '+cg.length);
 // the SVG's top-level groups become real layers
 var L1=doc.layers[0], tops=[]; for(var i=L1.pageItems.length-1;i>=0;i--) tops.push(L1.pageItems[i]);   // bottom -> top
 for(var i=0;i<tops.length;i++){ var g=tops[i]; var nl=doc.layers.add(); nl.name=g.name||('Layer '+i);
  if(g.typename=='GroupItem' && !g.clipped){ while(g.pageItems.length) g.pageItems[0].move(nl,ElementPlacement.PLACEATEND); g.remove(); } else g.move(nl,ElementPlacement.PLACEATEND); }
 if(L1.pageItems.length==0) L1.remove();
 for(var i=0;i<doc.layers.length;i++){ var l=doc.layers[i]; log(' layer '+l.name+' items '+l.pageItems.length+(l.pageItems.length?' first: '+l.pageItems[0].name:'')); }
 var so=new IllustratorSaveOptions(); so.embedLinkedFiles=false; so.pdfCompatible=true;
 doc.saveAs(new File(base.parent+'/'+NAME+'.ai'),so); log('saved');
 var o=new ExportOptionsPNG24(); o.artBoardClipping=true; o.transparency=true; o.antiAliasing=true; o.horizontalScale=100; o.verticalScale=100;
 doc.exportFile(new File(base+'/'+NAME+'_composite.png'),ExportType.PNG24,o); log('png');

}catch(e){ log('ERR '+e+' line '+e.line); }
var f=new File(base+'/'+NAME+'_open_log.txt'); f.encoding='UTF-8'; f.open('w'); f.write(LOG.join('\n')); f.close();
