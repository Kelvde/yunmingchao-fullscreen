(function () {
  'use strict';

  // 1) Warm up DNS / TCP / TLS before the page starts requesting subresources.
  try {
    var isTop = window === window.top;
    var hints = isTop ? [
      'https://mc.kurogames.com',
      'https://usercenter.kurogames.com',
      'https://aki-config-huoshan.aki-game.com',
      'https://cloud-game-sh.aki-game.com',
      'https://gamematrix.qq.com',
      'https://paas-gateway.vlinkcloud.cn'
    ] : [];
    if (!isTop && /(^|\.)kurogames\.com$/i.test(location.hostname)) {
      hints.push('https://usercenter.kurogames.com');
    }
    var hintsAdded = false;
    function addPreconnectHints() {
      if (hintsAdded || !document.head) return;
      hintsAdded = true;
      for (var i = 0; i < hints.length; i++) {
        var link = document.createElement('link');
        link.rel = 'preconnect';
        link.href = hints[i];
        link.setAttribute('data-ymc', 'preconnect');
        document.head.appendChild(link);
      }
    }
    if (document.head) {
      addPreconnectHints();
    } else {
      // At document-start the parser has usually not created <head> yet.
      // A microtask observer adds the hints as soon as <head> exists, before
      // the SPA creates its login iframe / starts its XHRs.
      try {
        var observer = new MutationObserver(function () {
          if (document.head) {
            addPreconnectHints();
            observer.disconnect();
          }
        });
        observer.observe(document, { childList: true, subtree: true });
      } catch (e) {}
      window.addEventListener('DOMContentLoaded', addPreconnectHints, { once: true });
    }
  } catch (e) {}

  function kill(event) {
    if (!event) return false;
    event.preventDefault();
    event.stopImmediatePropagation();
    return false;
  }

  // 2) Disable right-click menus, extra mouse buttons, link/image dragging and
  //    zoom gestures. Ordinary left clicks, right-button game input (contextmenu
  //    only), middle clicks and normal wheel scrolling keep working.
  window.addEventListener('contextmenu', kill, true);
  window.addEventListener('auxclick', function (e) { if (e.button !== 0) kill(e); }, true);
  window.addEventListener('mousedown', function (e) { if (e.button === 3 || e.button === 4) kill(e); }, true);
  window.addEventListener('mouseup', function (e) { if (e.button === 3 || e.button === 4) kill(e); }, true);
  window.addEventListener('dragstart', function (e) {
    var t = e.target;
    if (t && t.nodeType === 1 && (t.tagName === 'IMG' || t.tagName === 'A' || (t.closest && t.closest('a')))) {
      kill(e);
    }
  }, true);
  window.addEventListener('wheel', function (e) { if (e.ctrlKey) kill(e); }, { capture: true, passive: false });
  window.addEventListener('gesturestart', kill, true);
  window.addEventListener('gesturechange', kill, true);
  window.addEventListener('gestureend', kill, true);
  window.addEventListener('touchmove', function (e) {
    if (e.touches && e.touches.length > 1) kill(e);
  }, { capture: true, passive: false });

  // 3) Block browser-style shortcuts while leaving all ordinary game keys
  //    (WASD, Esc, Tab, Space, number keys and so on) untouched.
  window.addEventListener('keydown', function (e) {
    if (e.isComposing) return;
    var k = e.key || '';
    var ctrl = e.ctrlKey || e.metaKey;
    var alt = e.altKey;
    var lower = k.length === 1 ? k.toLowerCase() : k;
    var blocked = false;

    if (k === 'F3' || k === 'F5' || k === 'F7' || k === 'F11' || k === 'F12') blocked = true;
    if (k.indexOf('Browser') === 0) blocked = true;

    if (ctrl) {
      if (e.shiftKey) {
        blocked = (lower !== 'z');
      } else {
        // Keep clipboard / select-all / undo / redo usable in login fields.
        blocked = ('acvxzy'.indexOf(lower) === -1);
      }
    }
    if (alt && (k === 'ArrowLeft' || k === 'ArrowRight' || k === 'Home' || lower === 'd')) {
      blocked = true;
    }
    if (blocked) {
      e.preventDefault();
      e.stopImmediatePropagation();
    }
  }, true);

  // 4) Remove rubber-band/overscroll navigation visuals.
  function addStyle() {
    try {
      var style = document.createElement('style');
      style.setAttribute('data-ymc', 'overscroll');
      style.textContent = 'html,body{overscroll-behavior:none !important;}';
      (document.head || document.documentElement).appendChild(style);
    } catch (e) {}
  }
  if (document.documentElement) addStyle();
  else window.addEventListener('DOMContentLoaded', addStyle, { once: true });
})();
