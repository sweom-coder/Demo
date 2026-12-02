(function(){
  var n = 0;
  function poke(w, d){
    try {
      var doc = w.document;
      doc.dispatchEvent(new w.MouseEvent('mousemove', { bubbles: true, clientX: 2, clientY: 2 }));
      doc.dispatchEvent(new w.KeyboardEvent('keydown', { bubbles: true, key: 'Shift', code: 'ShiftLeft' }));
      doc.dispatchEvent(new w.KeyboardEvent('keyup', { bubbles: true, key: 'Shift', code: 'ShiftLeft' }));
      w.dispatchEvent(new w.MouseEvent('mousemove', { bubbles: true }));
      n++;
      if (d < 4) for (var j = 0; j < w.frames.length; j++) poke(w.frames[j], d + 1);
    } catch (e) { }
  }
  poke(window, 0);
  return n;
})()
