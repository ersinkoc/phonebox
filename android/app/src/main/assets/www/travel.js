const REPO_KEY = 'travelRepository';
const DRAFT_KEY = 'travelDraft';

function githubRepo(input) {
  const normalized = input.trim().replace(/\/$/, '');
  const cloneUrl = /^https:\/\/github\.com\//i;
  const slug = cloneUrl.test(normalized) ? normalized.replace(cloneUrl, '').replace(/\.git$/i, '') : normalized;
  return /^[A-Za-z0-9][A-Za-z0-9-]{0,38}\/[A-Za-z0-9._-]{1,100}$/.test(slug) && !/\/\.{1,2}$/.test(slug) ? slug : '';
}

function load(key) {
  try { return localStorage.getItem(key) || ''; } catch (_) { return ''; }
}

function save(key, value) {
  try {
    if (value) localStorage.setItem(key, value);
    else localStorage.removeItem(key);
    return true;
  } catch (_) { return false; }
}

export function initTravelMode({ preview, openLink, t, haptic }) {
  const byId = (id) => document.getElementById(id);
  const dialog = byId('travel');
  const closeButton = byId('travelClose');
  const repoField = byId('travelRepo');
  const repoStatus = byId('travelRepoStatus');
  const draft = byId('travelDraft');
  const draftStatus = byId('travelDraftStatus');
  const copy = byId('travelCopy');
  const linkStatus = byId('travelLinkStatus');
  const actions = byId('travelRepoActions');
  const links = [
    [byId('travelEdit'), 'editor', (repo) => `https://github.dev/${repo}`],
    [byId('travelCodespace'), 'codespace', (repo) => `https://codespaces.new/${repo}?quickstart=1`],
    [byId('travelPulls'), 'pulls', (repo) => `https://github.com/${repo}/pulls`],
    [byId('travelChecks'), 'checks', (repo) => `https://github.com/${repo}/actions`],
  ];
  let savedRepo = '';
  let opener;

  function renderLinks() {
    actions.hidden = !savedRepo || githubRepo(repoField.value) !== savedRepo;
    for (const [link, , url] of links) {
      if (actions.hidden) link.removeAttribute('href');
      else link.href = url(savedRepo);
    }
  }

  function close() {
    if (dialog.hidden) return false;
    dialog.hidden = true;
    opener.focus();
    return true;
  }

  function handleKey(event) {
    if (dialog.hidden) return false;
    if (event.key === 'Escape') {
      event.preventDefault();
      close();
    }
    if (event.key === 'Tab') {
      const controls = [...dialog.querySelectorAll('a[href], button:not(:disabled), input, textarea, summary')]
        .filter((element) => element.getClientRects().length);
      const first = controls[0], last = controls[controls.length - 1];
      const atEdge = document.activeElement === (event.shiftKey ? first : last);
      if (atEdge || !controls.includes(document.activeElement)) {
        event.preventDefault();
        (event.shiftKey ? last : first).focus();
      }
    }
    return true;
  }

  if (!preview) {
    savedRepo = githubRepo(load(REPO_KEY));
    repoField.value = savedRepo;
    draft.value = load(DRAFT_KEY).slice(0, draft.maxLength);
    copy.disabled = !draft.value;
    renderLinks();
    for (const button of [byId('ovTravel'), byId('travelOffline')]) {
      button.hidden = false;
      button.addEventListener('click', (event) => {
        event.stopPropagation();
        haptic();
        opener = button;
        linkStatus.textContent = '';
        dialog.hidden = false;
        closeButton.focus();
      });
    }
  }

  closeButton.addEventListener('click', close);
  repoField.addEventListener('input', () => {
    repoField.removeAttribute('aria-invalid');
    repoStatus.textContent = '';
    renderLinks();
  });
  byId('travelRepoForm').addEventListener('submit', (event) => {
    event.preventDefault();
    const repo = githubRepo(repoField.value);
    if (!repo && repoField.value.trim()) {
      repoField.setAttribute('aria-invalid', 'true');
      repoStatus.textContent = t('travel.invalidRepo');
      repoField.focus();
      return;
    }
    savedRepo = repoField.value = repo;
    renderLinks();
    repoStatus.textContent = t(save(REPO_KEY, repo) ? (repo ? 'travel.saved' : 'travel.cleared') : 'travel.storageError');
  });

  draft.addEventListener('input', () => {
    copy.disabled = !draft.value;
    draftStatus.textContent = save(DRAFT_KEY, draft.value) ? '' : t('travel.storageError');
  });
  copy.addEventListener('click', async () => {
    try {
      await navigator.clipboard.writeText(draft.value);
    } catch (_) {
      // The Android panel uses a local HTTP origin, where the async Clipboard API is unavailable.
      draft.focus();
      draft.select();
      if (!document.execCommand('copy')) {
        draftStatus.textContent = t('travel.copyManually');
        return;
      }
      copy.focus();
    }
    draftStatus.textContent = t('travel.copied');
  });

  if (openLink) {
    window.onTravelLinkError = () => { linkStatus.textContent = t('travel.linkError'); };
    for (const [link, destination] of [[byId('travelCodex'), 'codex'], ...links]) {
      link.addEventListener('click', (event) => {
        event.preventDefault();
        if (!link.hasAttribute('href')) return;
        linkStatus.textContent = openLink(destination, destination === 'codex' ? '' : savedRepo) ? '' : t('travel.linkError');
      });
    }
  }
  return { close, handleKey, isOpen: () => !dialog.hidden };
}
