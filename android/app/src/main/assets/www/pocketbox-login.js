document.getElementById('login').addEventListener('submit', async event => {
  event.preventDefault();
  const input = document.getElementById('code'), error = document.getElementById('error');
  const button = event.currentTarget.querySelector('button');
  button.disabled = true; error.textContent = '';
  try {
    const response = await fetch('/api/pocketbox/login', {
      method: 'POST', credentials: 'same-origin', cache: 'no-store',
      headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ code: input.value }),
    });
    input.value = '';
    const value = await response.json();
    if (!response.ok) throw new Error(value.error || 'Sign in failed');
    location.replace('/');
  } catch (failure) { error.textContent = failure.message || 'Sign in failed'; }
  finally { button.disabled = false; }
});
