'use strict';

(() => {
  const play = 'com.local.soundpad.play';
  const categoryMenu = document.getElementById('category');
  const soundMenu = document.getElementById('sound');
  const status = document.getElementById('status');
  const isObject = value => value !== null && typeof value === 'object' && !Array.isArray(value);
  let socket, context, inspector, timer;
  let categories = [], settings = {};

  function showBinding() {
    const { category, index, name, path } = settings;
    const sound = name || (index > 0 ? `音效 #${index}` : '') || path;
    document.getElementById('binding').textContent = [category, sound].filter(Boolean).join(' · ') || '尚未绑定音效';
    document.getElementById('path').textContent = path || '';
  }

  function resetMenu(menu, label) {
    const option = new Option(label, '');
    option.disabled = true;
    menu.replaceChildren(option);
    menu.selectedIndex = 0;
    menu.disabled = true;
  }

  function clearCatalog(message) {
    clearTimeout(timer);
    categories = [];
    resetMenu(categoryMenu, '暂无可选分类');
    resetMenu(soundMenu, '请先选择分类');
    status.textContent = message;
  }

  function currentCategory() {
    return categories[categoryMenu.selectedIndex - 1];
  }

  function showSounds() {
    const category = currentCategory();
    resetMenu(soundMenu, !category ? '请先选择分类' : category.sounds.length ? '请选择音效' : '此分类没有音效');
    if (!category?.sounds.length) return;
    const options = document.createDocumentFragment();
    category.sounds.forEach(sound => {
      const option = new Option(`#${sound.index}　${sound.name || sound.path}`, String(sound.index));
      option.title = sound.path;
      options.append(option);
    });
    soundMenu.append(options);
    soundMenu.disabled = false;
  }

  // Match Catalog.FindSound: use the name to distinguish clips sharing a file, then the saved row.
  function findSound(sounds, settings) {
    const index = Number(settings.index);
    const path = typeof settings.path === 'string' ? settings.path : '';
    const name = typeof settings.name === 'string' ? settings.name : '';
    if (!Number.isInteger(index) || index < 1 || index > 2147483647 || (!path && !name)) return;
    const foldedPath = path.toLowerCase();
    const matches = sounds.filter(sound => path ? sound.path.toLowerCase() === foldedPath : sound.name === name);
    if (matches.length === 1) return matches[0];
    const named = matches.filter(sound => sound.name === name);
    return named.length === 1 ? named[0] : named.find(sound => sound.index === index);
  }

  function restoreSelection() {
    const matches = categories.filter(category => category.key === settings.category);
    const category = matches.length === 1 ? matches[0] : matches.find(item => item.index === settings.categoryIndex);
    categoryMenu.selectedIndex = category ? categories.indexOf(category) + 1 : 0;
    showSounds();
    if (!category) return;
    const sound = findSound(category.sounds, settings);
    if (sound) soundMenu.selectedIndex = category.sounds.indexOf(sound) + 1;
  }

  function showCatalog(payload) {
    clearTimeout(timer);
    if (payload.error) { clearCatalog(`音效目录不可用。${payload.error}`); return; }
    if (!Array.isArray(payload.categories)) { clearCatalog('收到的音效目录格式有误。'); return; }
    categories = payload.categories.filter(category => isObject(category) && typeof category.key === 'string'
      && Number.isInteger(category.index) && typeof category.name === 'string' && Array.isArray(category.sounds))
      .map(category => ({ ...category, sounds: category.sounds.filter(sound => isObject(sound)
        && Number.isInteger(sound.index) && sound.index >= 1 && typeof sound.name === 'string' && typeof sound.path === 'string') }));
    resetMenu(categoryMenu, categories.length ? '请选择分类' : '目录中没有分类');
    const names = new Set(), duplicateNames = new Set(), keys = new Set(), duplicateKeys = new Set();
    for (const { name, key } of categories) {
      if (names.has(name)) duplicateNames.add(name);
      if (keys.has(key)) duplicateKeys.add(key);
      names.add(name);
      keys.add(key);
    }
    const options = document.createDocumentFragment();
    categories.forEach(category => {
      const label = duplicateNames.has(category.name) ? category.key : category.name || category.key;
      const option = new Option(duplicateKeys.has(category.key) ? `${label} (#${category.index})` : label, String(category.index));
      option.title = category.key;
      options.append(option);
    });
    categoryMenu.append(options);
    categoryMenu.disabled = !categories.length;
    restoreSelection();
    status.textContent = !categories.length ? 'Soundpad 目录为空。'
      : settings.index && soundMenu.selectedIndex === 0 ? '当前目录中未找到已绑定的音效。选择新音效即可替换。'
      : '选择音效后会自动保存。';
  }

  categoryMenu.onchange = showSounds;
  soundMenu.onchange = () => {
    const category = currentCategory();
    const sound = category?.sounds[soundMenu.selectedIndex - 1];
    if (!sound || socket?.readyState !== WebSocket.OPEN) return;
    const next = { ...settings, category: category.key, categoryIndex: category.index, index: sound.index, name: sound.name, path: sound.path };
    socket.send(JSON.stringify({ event: 'setSettings', context, payload: next }));
    settings = next;
    showBinding();
    status.textContent = '已选择音效。';
  };

  window.connectElgatoStreamDeckSocket = (port, uuid, registerEvent, _hostInfo, actionInfo) => {
    if (socket) {
      socket.onopen = socket.onmessage = socket.onerror = socket.onclose = null;
      socket.close();
    }
    clearCatalog('正在读取 Soundpad 音效目录…');
    let info;
    try { info = typeof actionInfo === 'string' ? JSON.parse(actionInfo) : actionInfo; } catch { /* malformed handshake */ }
    settings = isObject(info?.payload?.settings) ? info.payload.settings : {};
    showBinding();
    context = info?.context || uuid;
    inspector = uuid;
    if (info?.action !== play || !context || !/^\d{1,5}$/.test(String(port)) || port < 1 || port > 65535) {
      clearCatalog('宿主连接参数无效。'); return;
    }
    const offline = () => clearCatalog('与宿主的连接已断开。重新打开此属性页可再读取目录。');
    try { socket = new WebSocket(`ws://127.0.0.1:${port}`); } catch { offline(); return; }
    socket.onopen = () => {
      socket.send(JSON.stringify({ event: registerEvent, uuid }));
      socket.send(JSON.stringify({ event: 'sendToPlugin', action: play, context, payload: { request: 'catalog' } }));
      timer = setTimeout(() => { status.textContent = '尚未收到目录。请检查 Soundpad 和插件连接。'; }, 8000);
    };
    socket.onmessage = message => {
      let frame;
      try { frame = JSON.parse(message.data); } catch { return; }
      if (!isObject(frame) || !isObject(frame.payload) || (frame.action && frame.action !== play)
        || (frame.context && frame.context !== context && frame.context !== inspector)) return;
      if (frame.event === 'sendToPropertyInspector') showCatalog(frame.payload);
      if (frame.event === 'didReceiveSettings' && isObject(frame.payload.settings)) {
        settings = frame.payload.settings;
        showBinding();
        restoreSelection();
      }
    };
    socket.onerror = socket.onclose = offline;
  };
})();
