/*
 * The reel: the floating button opens the 74-second product video in a pop-up player. The video is only fetched when
 * the button is pressed (preload none), plays from the start each time, and stops when the player closes, whether by
 * its close button, Esc or a click outside the video.
 */
(() => {
  const open = document.getElementById('reelOpen');
  const dialog = document.getElementById('reelDialog');
  const video = document.getElementById('reelVideo');
  const close = document.getElementById('reelClose');
  if (!open || !dialog || !video || typeof dialog.showModal !== 'function') {
    if (open) open.hidden = true;
    return;
  }
  open.addEventListener('click', () => {
    dialog.showModal();
    video.currentTime = 0;
    video.play().catch(() => {});
  });
  close.addEventListener('click', () => dialog.close());
  dialog.addEventListener('click', e => { if (e.target === dialog) dialog.close(); });
  dialog.addEventListener('close', () => video.pause());
})();
