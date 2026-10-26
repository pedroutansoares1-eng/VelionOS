(() => {
  // `message` vazio ('') significa "conferido e aprovado", e `null` significa "não
  // sei": quando a conferência não pôde ser feita (limite de requisições estourado,
  // rede fora) ou o campo está vazio, o campo fica neutro. Antes ele ganhava o visto
  // verde nos dois casos — a tela afirmando um resultado que ninguém verificou.
  const state = (input, message) => {
    let node = input.parentElement?.querySelector('.validation-feedback');
    if (!node) { node = document.createElement('div'); node.className = 'validation-feedback small mt-1'; input.parentElement?.appendChild(node); }
    const neutro = message === null;
    // Anúncio acessível: a mensagem é trocada depois do foco, então o elemento
  // vive com aria-live e o leitor de tela o ouve sem re-focar o campo.
  node.setAttribute('aria-live', 'polite');
  node.textContent = message ? `⚠ ${message}` : '';
    node.className = `validation-feedback small mt-1${message ? ' text-danger' : neutro ? '' : ' text-success'}`;
    input.classList.toggle('is-invalid', !neutro && Boolean(message));
    input.classList.toggle('is-valid', !neutro && !message);
  };
  const debounce = (fn, delay = 500) => { let timer; return (...args) => { clearTimeout(timer); timer = setTimeout(() => fn(...args), delay); }; };
  document.addEventListener('DOMContentLoaded', () => {
    // Medidor de força da senha: aplica a política que o servidor publicou na
    // própria página (ValidationRules.Politica — comprimento, composição e bases
    // fracas), em vez de recriar a regra aqui. Recriada, ela divergiu: o medidor
    // mostrava barra verde cheia para "Senha123!", que o servidor recusa. O
    // servidor continua sendo a autoridade no submit.
    document.querySelectorAll('[data-password]').forEach(input => {
      let politica = {};
      try { politica = JSON.parse(input.dataset.passwordPolicy || '{}'); } catch { politica = {}; }

      const composicao = politica.composicao || [];
      const basesFracas = politica.basesFracas || [];
      const comprimentoMinimo = politica.comprimentoMinimo || 8;
      const testes = composicao.map(padrao => new RegExp(padrao));
      const criterios = testes.length + 2; // composição + comprimento + não ser previsível

      input.addEventListener('input', () => {
        const valor = input.value;
        const casca = valor.toLowerCase().replace(/[^\p{L}]/gu, '');
        const previsivel = basesFracas.includes(valor.toLowerCase()) || (casca !== '' && basesFracas.includes(casca));
        const atendidos = [
          valor.length >= comprimentoMinimo,
          ...testes.map(teste => teste.test(valor)),
          !previsivel
        ].filter(Boolean).length;
        const faltando = criterios - atendidos;

        const medidor = document.querySelector('#password-strength');
        if (!medidor) return;
        medidor.style.width = `${Math.round((atendidos / criterios) * 100)}%`;
        medidor.className = `progress-bar ${faltando > 2 ? 'bg-danger' : faltando ? 'bg-warning' : 'bg-success'}`;
      });
    });
    const confirm = document.querySelector('[data-confirm-password]'); if (confirm) confirm.addEventListener('input', () => state(confirm, confirm.value === document.querySelector('[data-password]')?.value ? '' : 'As senhas não conferem'));
    // Falha aberta: se o limite de requisições por IP estourar (429) ou a rede
    // cair, o campo não inventa aviso nem visto verde — fica neutro, e o servidor
    // revalida no submit. Sem o try, a resposta não-JSON virava erro de console. E
    // o campo esvaziado precisa limpar o aviso anterior, em vez de manter
    // "já está cadastrado" na tela.
    const unique = debounce(async (input, endpoint, parameter) => {
      if (!input.value) { state(input, null); return; }
      try {
        const response = await fetch(`${endpoint}?${parameter}=${encodeURIComponent(input.value)}`);
        const data = await response.json();
        state(input, Object.values(data).some(Boolean) ? 'Este valor já está cadastrado' : '');
      } catch { state(input, null); }
    });
    document.querySelectorAll('[data-check-username]').forEach(input => input.addEventListener('blur', () => unique(input, '/Account/CheckAvailability', 'username')));
    document.querySelectorAll('[data-check-email]').forEach(input => input.addEventListener('blur', () => unique(input, '/Account/CheckAvailability', 'email')));

    // Conferência de CPF/CNPJ pelo dígito verificador, feita no servidor
    // (/Customers/ValidarDocumento valida localmente, sem consultar a Receita).
    // Falha aberta: se a consulta não responder, o servidor continua sendo a
    // autoridade no submit e o erro aparece no resumo de validação.
    const documento = debounce(async input => {
      const digitos = input.value.replace(/\D/g, '');
      if (!digitos) { state(input, null); return; }
      try {
        const response = await fetch(`/Customers/ValidarDocumento?doc=${encodeURIComponent(digitos)}`);
        const data = await response.json();
        if (data.valido) { state(input, ''); return; }
        state(input, data.tipo ? `${data.tipo} inválido — verifique os números digitados` : data.mensagem);
      } catch { state(input, null); }
    });
    document.querySelectorAll('[data-check-document]').forEach(input => input.addEventListener('blur', () => documento(input)));
    // A11y de validação centralizada no site.js (opção com MENOS código: nenhum TagHelper/view muda —
    // um TagHelper precisaria ser injetado campo a campo e duplicaria a ligação já feita aqui via
    // data-valmsg-for do unobtrusive). aria-describedby aponta o input pro span de erro e aria-invalid
    // acompanha a classe field-validation-error/input-validation-error.
    const syncValidationAria = form => {
      form.querySelectorAll('input, select, textarea').forEach(input => {
        if (!input.name) return;
        const span = form.querySelector(`[data-valmsg-for="${input.name}"]`);
        if (!span) return;
        if (!span.id) span.id = `${input.name}-validation-message`;
        input.setAttribute('aria-describedby', span.id);
        const invalid = span.classList.contains('field-validation-error') || input.classList.contains('input-validation-error');
        input.setAttribute('aria-invalid', invalid ? 'true' : 'false');
      });
    };
    const invalidoNativo = input => !input.checkValidity() || input.matches(':invalid');
    // Foco no 1º erro: server-render (classe já no DOM na carga), client-side revalidado pelo
    // jquery validate (marcando input-validation-error) e validação nativa (span irmão
    // field-validation-error, aria-invalid="true" ou artefato checkValidity/:invalid).
    // Só cai no resumo quando o campo inválido não está no DOM (ex.: erro de nível de modelo).
    const primeiroInvalido = form =>
      [...form.querySelectorAll('input, select, textarea')].find(input =>
        input.classList.contains('input-validation-error') ||
        input.matches('[aria-invalid="true"]') ||
        invalidoNativo(input));
    const focusFirstError = form => {
      const invalid = primeiroInvalido(form);
      if (invalid) { invalid.focus(); return; }
      const resumo = form.querySelector('.validation-summary-errors');
      if (resumo) { resumo.setAttribute('tabindex', '-1'); resumo.focus(); }
    };
    // Delegação no document (em vez de listener por form): formulários inseridos
    // dinamicamente são cobertos sem re-registro, e não há listener a limpar quando
    // um form é removido do DOM.
    document.addEventListener('submit', event => {
      const form = event.target;
      if (!(form instanceof HTMLFormElement)) return;
      if (!form.checkValidity()) event.preventDefault(); // antes: só scrollIntoView no :invalid
      requestAnimationFrame(() => { syncValidationAria(form); focusFirstError(form); });
    });
    // Handler 'invalid' (nativo, dispara por campo na submissão): marca aria-invalid
    // em campos que falharam a validação nativa — sem sobrescrever o que o jquery
    // validate/unobtrusive já setou via field-validation-error/input-validation-error.
    document.addEventListener('invalid', event => {
      const input = event.target;
      if (input.name && [...event.target.form?.querySelectorAll(`[data-valmsg-for="${input.name}"]`) ?? []].every(span => !span.classList.contains('field-validation-error')) && !input.classList.contains('input-validation-error'))
        input.setAttribute('aria-invalid', 'true');
    }, true);
    // Falha de POST re-renderizada na carga: o foco cai direto no erro já presente.
    document.querySelectorAll('form').forEach(form => {
      syncValidationAria(form);
      if (primeiroInvalido(form)) focusFirstError(form);
    });

    // Substitui os antigos onsubmit="return confirm(...)" inline: o CSP com
    // nonce bloqueia atributos de evento inline, então a confirmação passa a
    // ser registrada por data-confirm.
    document.querySelectorAll('form[data-confirm]').forEach(form => form.addEventListener('submit', event => {
      if (!window.confirm(form.dataset.confirm)) event.preventDefault();
    }));

    // Sidebar mobile do app: espelha o comportamento do _PortalLayout —
    // backdrop (via box-shadow 100vmax no CSS), trava de scroll, foco no 1º
    // link ao abrir, Escape/clique-fora fecha, aria-expanded no toggle.
    const sidebarToggle = document.getElementById('sidebarToggle');
    const sidebar = document.getElementById('sidebar');
    if (sidebarToggle && sidebar) {
      // Trap de foco + scroll lock: o Tab circula dentro do menu aberto e o
      // overflow anterior do body é restaurado ao fechar (não assumido '').
      let prevOverflow = '';
      const focusable = 'a[href], button:not([disabled]), [tabindex]:not([tabindex="-1"])';
      const trapFocus = e => {
        if (e.key !== 'Tab') return;
        const itens = [...sidebar.querySelectorAll(focusable)];
        if (!itens.length) return;
        const primeiro = itens[0], ultimo = itens[itens.length - 1];
        if (e.shiftKey && (document.activeElement === primeiro || !sidebar.contains(document.activeElement))) { ultimo.focus(); e.preventDefault(); }
        else if (!e.shiftKey && document.activeElement === ultimo) { primeiro.focus(); e.preventDefault(); }
      };
      const setOpen = open => {
        sidebar.classList.toggle('show', open);
        sidebarToggle.setAttribute('aria-expanded', open ? 'true' : 'false');
        sidebarToggle.setAttribute('aria-label', open ? 'Fechar menu' : 'Abrir menu');
        if (open) { prevOverflow = document.body.style.overflow; document.body.style.overflow = 'hidden'; document.addEventListener('keydown', trapFocus); }
        else { document.body.style.overflow = prevOverflow; document.removeEventListener('keydown', trapFocus); }
        // O painel vem depois do toggle no DOM, mas o foco no 1º link pula
        // direto para o menu em vez de percorrer o topbar inteiro (WCAG 2.4.3).
        if (open) sidebar.querySelector('a, button')?.focus();
      };
      sidebarToggle.addEventListener('click', () => setOpen(!sidebar.classList.contains('show')));
      // composedPath() em vez de contains(): se algum handler reescrever o HTML
      // do botão, contains() devolve false e o painel fecha no próprio clique
      // de abertura.
      document.addEventListener('click', e => {
        if (window.innerWidth > 991.98) return;
        var caminho = e.composedPath();
        if (sidebar.classList.contains('show') && !caminho.includes(sidebar) && !caminho.includes(sidebarToggle)) setOpen(false);
      });
      document.addEventListener('keydown', e => {
        if (e.key === 'Escape' && sidebar.classList.contains('show')) { setOpen(false); sidebarToggle.focus(); }
      });
      window.addEventListener('resize', () => {
        if (window.innerWidth > 991.98 && sidebar.classList.contains('show')) setOpen(false);
      });
    }
  });
})();
