(function(){
  function label(e){ return ((e.innerText || e.value || e.alt || e.title || '') + '').replace(/[\s\[\]]/g, ''); }
  function find(w, sel, depth){
    try {
      var els = w.document.querySelectorAll(sel);
      for (var i = 0; i < els.length; i++) if (label(els[i]) === '로그아웃') { els[i].click(); return true; }
      if (depth < 4) for (var j = 0; j < w.frames.length; j++) if (find(w.frames[j], sel, depth + 1)) return true;
    } catch (x) { }
    return false;
  }
  return find(window, 'a,button,input[type=button],input[type=submit],input[type=image],img', 0)
      || find(window, 'span,div,li,td', 0);
})()
