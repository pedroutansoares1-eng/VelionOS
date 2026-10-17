(() => {
  const state = (input, message) => {
    let node = input.parentElement?.querySelector('.validation-feedback');
    if (!node) { node = document.createElement('div'); node.className = 'validation-feedback small mt-1'; input.parentElement?.appendChild(node); }
    node.textContent = message ? `⚠ ${message}` : '';
    node.className = `validation-feedback small mt-1 ${message ? 'text-danger' : 'text-success'}`;
    input.classList.toggle('is-invalid', Boolean(message));
    if (!message) input.classList.add('is-valid');
  };
  const debounce = (fn, delay = 500) => { let timer; return (...args) => { clearTimeout(timer); timer = setTimeout(() => fn(...args), delay); }; };
  document.addEventListener('DOMContentLoaded', () => {
    document.querySelectorAll('[data-name-field]').forEach(input => input.addEventListener('input', () => { input.value = input.value.replace(/[^\p{L} ]/gu, '').replace(/(^|\s)\p{L}/gu, value => value.toUpperCase()); }));
    document.querySelectorAll('[data-password]').forEach(input => input.addEventListener('input', () => { const missing = [input.value.length >= 8, /[A-Z]/.test(input.value), /[a-z]/.test(input.value), /\d/.test(input.value), /[^a-zA-Z0-9]/.test(input.value)].filter(valid => !valid).length; const meter = document.querySelector('#password-strength'); if (meter) { meter.style.width = `${(5 - missing) * 20}%`; meter.className = `progress-bar ${missing > 2 ? 'bg-danger' : missing ? 'bg-warning' : 'bg-success'}`; } }));
    const confirm = document.querySelector('[data-confirm-password]'); if (confirm) confirm.addEventListener('input', () => state(confirm, confirm.value === document.querySelector('[data-password]')?.value ? '' : 'As senhas não conferem'));
    const unique = debounce(async (input, endpoint, parameter) => { if (!input.value) return; const response = await fetch(`${endpoint}?${parameter}=${encodeURIComponent(input.value)}`); const data = await response.json(); state(input, Object.values(data).some(Boolean) ? 'Este valor já está cadastrado' : ''); });
    document.querySelectorAll('[data-check-username]').forEach(input => input.addEventListener('blur', () => unique(input, '/Account/CheckAvailability', 'username')));
    document.querySelectorAll('[data-check-email]').forEach(input => input.addEventListener('blur', () => unique(input, '/Account/CheckAvailability', 'email')));
    document.querySelectorAll('form').forEach(form => form.addEventListener('submit', event => { if (!form.checkValidity()) { event.preventDefault(); form.querySelector(':invalid')?.scrollIntoView({ behavior: 'smooth', block: 'center' }); } }));

    // Substitui os antigos onsubmit="return confirm(...)" inline: o CSP com
    // nonce bloqueia atributos de evento inline, então a confirmação passa a
    // ser registrada por data-confirm.
    document.querySelectorAll('form[data-confirm]').forEach(form => form.addEventListener('submit', event => {
      if (!window.confirm(form.dataset.confirm)) event.preventDefault();
    }));
  });
})();
