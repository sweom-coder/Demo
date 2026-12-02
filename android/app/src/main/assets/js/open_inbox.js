(function(){
  // 메일함 목록에서 '받은메일함' 링크를 눌러 목록 프레임을 받은메일함으로 돌려놓는다(최상위 페이지는 이동하지 않음).
  function find(w, depth){
    try {
      var els = w.document.querySelectorAll('a,span,li,td,div');
      for (var i = 0; i < els.length; i++) {
        var t = (els[i].textContent || '').replace(/\s+/g, '');
        if (/^받은(메일|편지)함\d*$/.test(t)) {
          var a = els[i].closest ? (els[i].closest('a') || els[i]) : els[i];
          a.click();
          return true;
        }
      }
      if (depth < 4) for (var j = 0; j < w.frames.length; j++) if (find(w.frames[j], depth + 1)) return true;
    } catch (e) { }
    return false;
  }
  return find(window, 0);
})()
