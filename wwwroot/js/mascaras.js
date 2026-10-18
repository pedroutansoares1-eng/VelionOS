(() => {
  const instances = new WeakMap();
  const digits = value => (value || '').replace(/\D/g, '');
  const feedback = (input, message) => {
    let node = input.parentElement?.querySelector('.validation-feedback');
    if (!node) { node = document.createElement('div'); node.className = 'validation-feedback small mt-1'; input.parentElement?.appendChild(node); }
    node.textContent = message ? `⚠ ${message}` : '';
    node.className = `validation-feedback small mt-1 ${message ? 'text-danger' : ''}`;
    input.classList.toggle('is-invalid', Boolean(message));
    if (!message) input.classList.remove('is-valid');
  };
  const mask = (input, options) => {
    instances.get(input)?.destroy();
    const instance = IMask(input, options);
    instances.set(input, instance);
    return instance;
  };
  const setupCpfCnpj = input => {
    const instance = mask(input, {
      mask: [{ mask: '000.000.000-00' }, { mask: '00.000.000/0000-00' }],
      dispatch: (appended, dynamicMasked) => {
        const value = (dynamicMasked.value + appended).replace(/\D/g, '');
        return dynamicMasked.compiledMasks[value.length > 11 ? 1 : 0];
      },
      lazy: false,
      prepare: value => value.replace(/\D/g, '')
    });
    input.inputMode = 'numeric';
    instance.on('accept', () => {
      const length = digits(instance.value).length;
      if (length < 11) feedback(input, '');
    });
    instance.on('complete', () => {
      clearTimeout(input._validationTimer);
      input._validationTimer = setTimeout(async () => {
        const response = await fetch(`/Customers/ValidarDocumento?doc=${encodeURIComponent(instance.value)}`);
        const result = await response.json();
        feedback(input, result.valido ? '' : result.mensagem || 'CPF/CNPJ inválido');
        if (result.valido) input.classList.add('is-valid');
      }, 500);
    });
  };
  const setupPhone = input => {
    const instance = mask(input, {
      mask: [{ mask: '(00) 0000-0000' }, { mask: '(00) 00000-0000' }],
      dispatch: (appended, dynamicMasked) => {
        const value = (dynamicMasked.value + appended).replace(/\D/g, '');
        return dynamicMasked.compiledMasks[value.length > 10 ? 1 : 0];
      },
      lazy: false,
      prepare: value => value.replace(/\D/g, '')
    });
    input.inputMode = 'numeric';
    input.addEventListener('keydown', event => { if (!/\d|Backspace|Delete|Arrow/.test(event.key) && !event.ctrlKey && !event.metaKey) event.preventDefault(); });
  };
  const setupCep = input => {
    const instance = mask(input, { mask: '00000-000', lazy: false, prepare: value => value.replace(/\D/g, '') });
    input.inputMode = 'numeric';
    instance.on('complete', async () => {
      const spinner = document.createElement('span'); spinner.className = 'ms-2 text-primary fa-solid fa-spinner fa-spin'; input.after(spinner);
      try {
        const response = await fetch(`https://viacep.com.br/ws/${digits(instance.value)}/json/`);
        const data = await response.json();
        if (data.erro) { feedback(input, 'CEP não encontrado — preencha manualmente'); return; }
        const address = document.querySelector('[data-address-field]');
        if (address && !address.value.trim()) address.value = [data.logradouro, data.bairro, data.localidade && `${data.localidade} - ${data.uf}`].filter(Boolean).join(', ');
        feedback(input, '');
      } catch { feedback(input, 'CEP não encontrado — preencha manualmente'); }
      finally { spinner.remove(); }
    });
    instance.on('accept', () => { if (digits(instance.value).length < 8) feedback(input, ''); });
  };
  const setupCurrency = input => mask(input, { mask: 'R$ num', blocks: { num: { mask: Number, scale: 2, signed: false, thousandsSeparator: '.', radix: ',', mapToRadix: ['.'], padFractionalZeros: true, normalizeZeros: true, min: 0 } }, lazy: false });
  const initialize = root => {
    if (typeof IMask === 'undefined') return;
    root.querySelectorAll('.campo-cpf-cnpj, [data-mask="cpfcnpj"]').forEach(setupCpfCnpj);
    root.querySelectorAll('.campo-telefone, [data-mask="phone"]').forEach(setupPhone);
    root.querySelectorAll('.campo-cep, [data-mask="cep"]').forEach(setupCep);
    root.querySelectorAll('.campo-valor, [data-mask="currency"]').forEach(setupCurrency);
  };
  document.addEventListener('DOMContentLoaded', () => {
    initialize(document);
    document.querySelectorAll('form').forEach(form => form.addEventListener('submit', () => {
      form.querySelectorAll('.campo-cpf-cnpj, .campo-telefone, .campo-cep').forEach(input => { input.value = digits(input.value); });
      form.querySelectorAll('.campo-valor').forEach(input => {
        // Só desformata o que está no padrão da máscara ("R$ 1.234,56"). Um valor
        // já no formato do navegador ("1234.00") não pode passar por aqui: o ponto
        // seria lido como separador de milhar e o valor sairia 100x maior.
        const valor = input.value.trim();
        if (!/R\$|,/.test(valor)) return;
        input.value = valor.replace(/R\$\s?/g, '').replace(/\./g, '').replace(',', '.');
      });
    }));
  });
  window.GestProMasks = { initialize };
})();
