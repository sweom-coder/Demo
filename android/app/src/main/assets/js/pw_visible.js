(function(){
  function vis(d){
    var a = d.querySelectorAll('input[type=password]');
    for (var i = 0; i < a.length; i++) {
      var e = a[i], r = e.getBoundingClientRect(), s = (d.defaultView || window).getComputedStyle(e);
      if (r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none') return true;
    }
    return false;
  }
  function walk(w, depth){
    try { if (vis(w.document)) return true;
          if (depth < 4) for (var j = 0; j < w.frames.length; j++) if (walk(w.frames[j], depth + 1)) return true;
    } catch (x) { }
    return false;
  }
  return walk(window, 0);
})()
