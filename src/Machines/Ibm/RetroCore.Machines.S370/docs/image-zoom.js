/*
 * image-zoom.js - reusable zoom and pan for any <img> on a page.
 *
 * Use:
 *   <script src="image-zoom.js"></script>
 *   ImageZoom.attach(document.getElementById('photo'));
 *   ImageZoom.attachAll('img.zoom');       // every match
 *
 * What the reader can do on an attached picture:
 *   - mouse wheel: zoom in and out around the mouse pointer
 *   - drag with the mouse (or one finger): move the zoomed picture
 *   - two fingers: pinch to zoom
 *   - double-click: zoom in 2x at that spot, or back to fit when zoomed
 *   - keys when the picture has focus: + and - zoom, 0 back to fit, arrows move
 *   - the small buttons in the corner: zoom in, zoom out, fit
 * The zoom resets by itself when the picture's src changes, so it works in a pop-up
 * that shows a different photo each time it opens.
 *
 * No libraries, no build step. The picture is wrapped in a box that clips it; the
 * picture keeps its own size and CSS, and the zoom is a CSS transform on it.
 */
(function () {
  'use strict';

  /** Smallest zoom is "fit" (1); largest is this many times fit. */
  var MAX_SCALE = 12;
  /** How much one wheel notch zooms. */
  var WHEEL_STEP = 1.2;

  var styleAdded = false;

  /** Adds the shared CSS once per page. */
  function addStyle() {
    if (styleAdded) { return; }
    styleAdded = true;
    var css =
      '.iz-box{position:relative;overflow:hidden;touch-action:none;cursor:zoom-in;outline-offset:2px}' +
      '.iz-box.iz-on{cursor:grab}.iz-box.iz-drag{cursor:grabbing}' +
      '.iz-box>img{display:block;transform-origin:0 0;user-select:none;-webkit-user-drag:none;will-change:transform}' +
      '.iz-bar{position:absolute;right:6px;bottom:6px;display:flex;gap:4px;opacity:.85}' +
      '.iz-bar button{all:unset;box-sizing:border-box;width:32px;height:32px;border-radius:6px;' +
      'background:rgb(0 0 0/.65);color:#fff;font:600 18px/32px system-ui,sans-serif;text-align:center;cursor:pointer}' +
      '.iz-bar button:focus-visible{outline:2px solid #fff}' +
      '.iz-hint{position:absolute;left:6px;bottom:6px;padding:2px 6px;border-radius:4px;' +
      'background:rgb(0 0 0/.55);color:#fff;font:12px system-ui,sans-serif;pointer-events:none}' +
      '@media (prefers-reduced-motion:no-preference){.iz-box>img.iz-anim{transition:transform .15s ease-out}}';
    var st = document.createElement('style');
    st.textContent = css;
    document.head.appendChild(st);
  }

  /** Keeps x between lo and hi. */
  function clamp(x, lo, hi) { return x < lo ? lo : (x > hi ? hi : x); }

  /**
   * Makes one picture zoomable. Calling it twice on the same picture does nothing.
   * Returns an object with reset(), zoomBy(factor) and the box element.
   */
  function attach(img) {
    if (!img || img.__imageZoom) { return img && img.__imageZoom; }
    addStyle();

    var box = document.createElement('div');
    box.className = 'iz-box';
    box.tabIndex = 0;
    box.setAttribute('role', 'group');
    box.setAttribute('aria-label', 'Picture: scroll or use + and - to zoom, drag to move, 0 to fit');
    img.parentNode.insertBefore(box, img);
    box.appendChild(img);
    img.draggable = false;

    var bar = document.createElement('div');
    bar.className = 'iz-bar';
    bar.innerHTML = '<button type="button" aria-label="Zoom in">+</button>' +
      '<button type="button" aria-label="Zoom out">−</button>' +
      '<button type="button" aria-label="Fit">⤢</button>';
    box.appendChild(bar);

    var hint = document.createElement('div');
    hint.className = 'iz-hint';
    hint.textContent = 'Scroll to zoom';
    box.appendChild(hint);

    // Current view: scale s, then shift (x, y) in box pixels.
    var s = 1, x = 0, y = 0;
    var pointers = new Map();
    var last = null;          // last single-pointer position while dragging
    var pinch = null;         // { d: distance, s, mx, my } at the start of a pinch

    /** Applies the view, keeping the picture from leaving the box. */
    function apply(animate) {
      var w = img.offsetWidth, h = img.offsetHeight;
      if (s <= 1) { s = 1; x = 0; y = 0; }
      else {
        x = clamp(x, w - w * s, 0);
        y = clamp(y, h - h * s, 0);
      }
      img.classList.toggle('iz-anim', !!animate);
      img.style.transform = 'translate(' + x + 'px,' + y + 'px) scale(' + s + ')';
      box.classList.toggle('iz-on', s > 1);
      hint.hidden = s > 1;
    }

    /** Zooms by factor f around the point (px, py) in box pixels. */
    function zoomAt(f, px, py, animate) {
      var ns = clamp(s * f, 1, MAX_SCALE);
      f = ns / s;
      x = px - (px - x) * f;
      y = py - (py - y) * f;
      s = ns;
      apply(animate);
    }

    /** Point of a mouse or touch event, relative to the picture's top-left corner. */
    function local(ev) {
      var r = box.getBoundingClientRect();
      return { x: ev.clientX - r.left - img.offsetLeft, y: ev.clientY - r.top - img.offsetTop };
    }

    function centre() { return { x: img.offsetWidth / 2, y: img.offsetHeight / 2 }; }

    function reset() { s = 1; x = 0; y = 0; apply(false); }

    box.addEventListener('wheel', function (ev) {
      ev.preventDefault();
      var p = local(ev);
      zoomAt(ev.deltaY < 0 ? WHEEL_STEP : 1 / WHEEL_STEP, p.x, p.y, false);
    }, { passive: false });

    box.addEventListener('pointerdown', function (ev) {
      if (ev.target.closest('.iz-bar')) { return; }
      box.setPointerCapture(ev.pointerId);
      pointers.set(ev.pointerId, local(ev));
      if (pointers.size === 1) { last = local(ev); }
      else if (pointers.size === 2) {
        var a = Array.from(pointers.values());
        pinch = { d: Math.hypot(a[0].x - a[1].x, a[0].y - a[1].y) || 1, s: s,
          mx: (a[0].x + a[1].x) / 2, my: (a[0].y + a[1].y) / 2 };
        last = null;
      }
      box.classList.add('iz-drag');
    });

    box.addEventListener('pointermove', function (ev) {
      if (!pointers.has(ev.pointerId)) { return; }
      var p = local(ev);
      pointers.set(ev.pointerId, p);
      if (pinch && pointers.size === 2) {
        var a = Array.from(pointers.values());
        var d = Math.hypot(a[0].x - a[1].x, a[0].y - a[1].y);
        zoomAt((pinch.s * d / pinch.d) / s, pinch.mx, pinch.my, false);
      } else if (last && s > 1) {
        x += p.x - last.x;
        y += p.y - last.y;
        last = p;
        apply(false);
      }
    });

    function up(ev) {
      pointers.delete(ev.pointerId);
      if (pointers.size < 2) { pinch = null; }
      if (pointers.size === 1) { last = Array.from(pointers.values())[0]; }
      if (pointers.size === 0) { last = null; box.classList.remove('iz-drag'); }
    }
    box.addEventListener('pointerup', up);
    box.addEventListener('pointercancel', up);

    box.addEventListener('dblclick', function (ev) {
      if (ev.target.closest('.iz-bar')) { return; }
      if (s > 1) { reset(); } else { var p = local(ev); zoomAt(2, p.x, p.y, true); }
    });

    box.addEventListener('keydown', function (ev) {
      var c = centre(), k = ev.key, step = 40;
      if (k === '+' || k === '=') { zoomAt(WHEEL_STEP, c.x, c.y, true); }
      else if (k === '-' || k === '_') { zoomAt(1 / WHEEL_STEP, c.x, c.y, true); }
      else if (k === '0') { reset(); }
      else if (k === 'ArrowLeft' && s > 1) { x += step; apply(true); }
      else if (k === 'ArrowRight' && s > 1) { x -= step; apply(true); }
      else if (k === 'ArrowUp' && s > 1) { y += step; apply(true); }
      else if (k === 'ArrowDown' && s > 1) { y -= step; apply(true); }
      else { return; }
      ev.preventDefault();
    });

    var btn = bar.querySelectorAll('button');
    btn[0].addEventListener('click', function () { var c = centre(); zoomAt(1.5, c.x, c.y, true); });
    btn[1].addEventListener('click', function () { var c = centre(); zoomAt(1 / 1.5, c.x, c.y, true); });
    btn[2].addEventListener('click', reset);

    // A new picture (pop-up showing another device) starts at fit.
    new MutationObserver(reset).observe(img, { attributes: true, attributeFilter: ['src'] });
    img.addEventListener('load', reset);
    // Keep the box hidden when the picture is hidden.
    new MutationObserver(function () { box.hidden = img.hidden; })
      .observe(img, { attributes: true, attributeFilter: ['hidden'] });
    box.hidden = img.hidden;

    var api = { box: box, reset: reset, zoomBy: function (f) { var c = centre(); zoomAt(f, c.x, c.y, true); } };
    img.__imageZoom = api;
    return api;
  }

  /** Makes every picture matching the CSS selector zoomable. */
  function attachAll(selector) {
    var list = document.querySelectorAll(selector);
    for (var i = 0; i < list.length; i++) { attach(list[i]); }
  }

  window.ImageZoom = { attach: attach, attachAll: attachAll };
})();
