(function(){
  var dateRe = /\d{4}[\/.\-]\d{1,2}[\/.\-]\d{1,2}\s+\d{1,2}:\d{2}/, sizeRe = /\d+(\.\d+)?\s?(B|KB|MB|GB)\b/;
  var rows = [];
  function isRow(t){ return t && t.length < 800 && dateRe.test(t) && sizeRe.test(t); }
  function scan(w, depth){
    var doc; try { doc = w.document; if (!doc) return; } catch (e) { return; }
    var els = doc.querySelectorAll('tr,li,[role=row]');
    if (els.length === 0) els = doc.querySelectorAll('div');
    for (var i = 0; i < els.length && rows.length < 40; i++) {
      var e = els[i], t = e.innerText || '';
      if (!isRow(t)) continue;
      var inner = false;
      for (var c = 0; c < e.children.length; c++) if (isRow(e.children[c].innerText || '')) { inner = true; break; }
      if (inner) continue;
      var cells = [];
      var tds = e.querySelectorAll('td,[role=cell],[role=gridcell]');
      for (var k = 0; k < tds.length; k++) { var x = (tds[k].innerText || '').trim(); if (x) cells.push(x); }
      var cls = (e.className || '') + ' ' + Array.prototype.map.call(e.querySelectorAll('[class]'), function(n){ return n.className; }).join(' ');
      var fw = 400; try { fw = parseInt((w.getComputedStyle(e).fontWeight || '400'), 10); } catch (x2) { }
      var bold = fw >= 600 || !!e.querySelector('b,strong');
      if (!bold) { var s = e.querySelectorAll('td,span,a'); for (var m = 0; m < s.length && m < 30; m++) { try { if (parseInt(w.getComputedStyle(s[m]).fontWeight, 10) >= 600) { bold = true; break; } } catch (x3) { } } }
      rows.push({ t: t, c: cells, u: bold || /unread|unseen|noread|new_?mail|\bnew\b/i.test(cls) });
    }
    if (depth < 4) for (var j = 0; j < w.frames.length; j++) scan(w.frames[j], depth + 1);
  }
  scan(window, 0);
  return rows;
})()
