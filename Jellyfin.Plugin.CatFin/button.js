// Adds the "post to messengers" button to the page of a film, a series or a season, for administrators.
(function () {
  const t = (english, inRussian) => /^ru\b/i.test(document.documentElement.lang) ? inRussian : english;

  function resultText(result) {
    switch (result.Status) {
      case 'Checked': return t('Being sent to messengers', 'Отправляется в мессенджеры');
      case 'Empty': return t('There is nothing to post here', 'Здесь нечего отправлять');
      case 'NoDestination': return t('There is nowhere to post: set up a destination in the CatFin settings', 'Некуда отправлять: настройте получателя в настройках CatFin');
      case 'NotReady': return t('The library is being scanned, try again later', 'Медиатека сканируется, попробуйте позже');
      case 'Busy': return t('Messages are being sent right now, try again in a minute', 'Сообщения уже отправляются, попробуйте через минуту');
      default: return result.Status;
    }
  }

  function post(item, button) {
    button.disabled = true;
    ApiClient.ajax({ type: 'POST', url: ApiClient.getUrl('CatFin/Announce', { id: item.Id }), dataType: 'json' })
      .then(result => Dashboard.alert(resultText(result)),
        () => Dashboard.alert(t('Could not send, see the Jellyfin log for the reason', 'Не удалось отправить, причина в логе Jellyfin')))
      .finally(() => { button.disabled = false; });
  }

  function draw(item) {
    const title = t('Post to messengers', 'Сообщить в мессенджер');
    const name = item.Type === 'Season' ? item.SeriesName + ', ' + item.Name : item.Name;
    // A string, not an object: the polyfill of Jellyfin does not know the newer form.
    const button = document.createElement('button', 'emby-button');
    button.type = 'button';
    button.className = 'button-flat detailButton emby-button btnCatFin';
    button.title = title;
    button.setAttribute('aria-label', title);
    button.innerHTML = '<div class="detailButton-content"><span class="material-icons detailButton-icon campaign" aria-hidden="true"></span></div>';
    // The channel may have many readers, so a slip of the finger must not post.
    button.addEventListener('click', () => Dashboard.confirm(
      t('Post to all enabled destinations: ', 'Отправить всем включённым получателям: ') + name + '?', title,
      confirmed => { if (confirmed) { post(item, button); } }));
    return button;
  }

  document.addEventListener('viewshow', async event => {
    const page = event.target;
    if (page.id !== 'itemDetailPage') {
      return;
    }

    page.querySelectorAll('.btnCatFin').forEach(button => button.remove());
    const address = location.hash;
    const id = new URLSearchParams(address.split('?')[1]).get('id');
    const user = id && await ApiClient.getCurrentUser();
    if (!user || !user.Policy.IsAdministrator) {
      return;
    }

    const item = await ApiClient.getItem(user.Id, id);
    // Another page may have been opened meanwhile.
    if (location.hash !== address || !['Movie', 'Series', 'Season'].includes(item.Type)) {
      return;
    }

    const buttons = page.querySelector('.mainDetailButtons');
    if (buttons && !buttons.querySelector('.btnCatFin')) {
      buttons.insertBefore(draw(item), buttons.querySelector('.btnMoreCommands'));
    }
  });
})();
