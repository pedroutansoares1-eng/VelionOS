using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GestPro.Validation;

public static class ValidationRules
{
    public static string Digits(string? value) => Regex.Replace(value ?? "", "\\D", "");

    public static bool IsCpfOrCnpj(string? value)
    {
        var digits = Digits(value);
        return digits.Length == 11 ? IsCpf(digits) : digits.Length == 14 && IsCnpj(digits);
    }

    public static bool IsCpf(string digits)
    {
        if (digits.Length != 11 || digits.Distinct().Count() == 1) return false;
        var sum = 0;
        for (var i = 0; i < 9; i++) sum += (digits[i] - '0') * (10 - i);
        var check = (sum * 10) % 11; if (check == 10) check = 0;
        if (check != digits[9] - '0') return false;
        sum = 0;
        for (var i = 0; i < 10; i++) sum += (digits[i] - '0') * (11 - i);
        check = (sum * 10) % 11; if (check == 10) check = 0;
        return check == digits[10] - '0';
    }

    public static bool IsCnpj(string digits)
    {
        if (digits.Length != 14 || digits.Distinct().Count() == 1) return false;
        var weights = new[] { 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2 };
        var sum = weights.Select((w, i) => w * (digits[i] - '0')).Sum();
        var check = sum % 11 < 2 ? 0 : 11 - sum % 11;
        if (check != digits[12] - '0') return false;
        weights = new[] { 6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2 };
        sum = weights.Select((w, i) => w * (digits[i] - '0')).Sum();
        check = sum % 11 < 2 ? 0 : 11 - sum % 11;
        return check == digits[13] - '0';
    }

    /// <summary>Comprimento mínimo da senha.</summary>
    public const int ComprimentoMinimoDeSenha = 8;

    /// <summary>Comprimento máximo aceito nos campos de senha.</summary>
    public const int ComprimentoMaximoDeSenha = 100;

    /// <summary>Mínimo de letras num nome de pessoa.</summary>
    public const int MinimoDeLetrasNoNome = 3;

    /// <summary>Comprimento máximo dos campos de nome.</summary>
    public const int ComprimentoMaximoDoNome = 150;

    /// <summary>Mensagem do comprimento máximo do nome.</summary>
    /// <remarks>Mesma limitação de <see cref="MensagemTamanhoDeSenha"/>: o texto diz o número porque argumento de atributo exige constante.</remarks>
    public const string MensagemTamanhoDoNome = "Informe um nome de até 150 caracteres";

    /// <summary>
    /// Mensagem do comprimento máximo, para o [StringLength] dos campos de senha.
    /// </summary>
    /// <remarks>
    /// Ao contrário das outras, esta precisa ser <c>const</c>: argumento de atributo
    /// não aceita valor calculado, e interpolação de <c>int</c> não é constante para o
    /// C#. O número repetido na frase é conferido por teste
    /// (ValidationRulesTests.MensagensDescrevemOsLimitesQueAsRegrasAplicam), porque aqui o
    /// compilador não consegue impedir a divergência.
    /// </remarks>
    public const string MensagemTamanhoDeSenha =
        "A senha deve ter no máximo 100 caracteres";

    /// <summary>
    /// Mensagem da regra de senha forte, uma só para o atributo e para quem valida
    /// no controller.
    /// </summary>
    /// <remarks>
    /// Existia uma segunda cópia no controller de usuários, que ficou dizendo
    /// "8 caracteres" (exatos) depois que esta frase passou a falar em "pelo menos".
    /// Descrever a mesma regra em dois lugares é o defeito que a fase 17 corrigiu no
    /// medidor; aqui é o mesmo defeito, no texto.
    /// </remarks>
    public static readonly string MensagemSenhaForte = FormattableString.Invariant(
        $"A senha deve ter pelo menos {ComprimentoMinimoDeSenha} caracteres, maiúscula, minúscula, número e caractere especial; senhas óbvias não são permitidas.");

    /// <summary>
    /// Composição mínima exigida, uma expressão regular por regra.
    /// </summary>
    /// <remarks>
    /// É dado, e não código repetido, porque dois consumidores precisam da mesma
    /// lista: <see cref="IsStrongPassword"/> e o medidor de força da tela de
    /// usuário, que aplica a política publicada na página (<see cref="Politica"/>).
    /// Com as duas versões separadas, o medidor mostrava barra verde cheia para
    /// senhas que o servidor recusava.
    /// </remarks>
    public static readonly IReadOnlyList<string> ComposicaoDeSenha = new[]
    {
        "[A-Z]",         // uma letra maiúscula
        "[a-z]",         // uma letra minúscula
        "\\d",           // um número
        "[^a-zA-Z0-9]"   // um caractere especial
    };

    /// <summary>
    /// Bases fracas: uma senha que é só uma dessas palavras — mesmo decorada com
    /// maiúscula, dígito e símbolo — continua sendo a primeira coisa que alguém
    /// tenta.
    /// </summary>
    /// <remarks>
    /// A comparação original era por igualdade, e por isso nunca decidia nada: as
    /// quatro entradas da lista antiga ("password", "senha123", "qwerty123",
    /// "12345678") já reprovavam nas regras de composição — nenhuma tem maiúscula
    /// e símbolo —, enquanto as variantes que a lista parecia querer barrar
    /// ("Senha123!", "Qwerty123!") passavam. A comparação passou a ser por
    /// conteúdo, sobre a casca alfabética da senha: "Senha123!" vira "senha" e é
    /// recusada; "SenhaForte@123" vira "senhaforte" e continua aceita, porque a
    /// regra não pune quem usa uma palavra fraca como parte de uma senha maior.
    /// </remarks>
    public static readonly IReadOnlyList<string> BasesFracas = new[]
    {
        "password", "senha", "qwerty", "asdf", "admin", "abc", "gestpro", "welcome", "letmein", "brasil"
    };

    /// <summary>
    /// Política de senha, para a tela não afirmar o contrário do que o servidor
    /// decide.
    /// </summary>
    /// <remarks>
    /// Não é segredo: é a mesma informação que a mensagem de erro já entrega. O
    /// servidor continua sendo a autoridade — isto existe para o medidor de força
    /// aplicar a regra real em vez de uma cópia que envelhece.
    /// </remarks>
    public static PoliticaDeSenha Politica { get; } =
        new(ComprimentoMinimoDeSenha, ComposicaoDeSenha, BasesFracas);

    /// <summary>Política serializada para o atributo que o medidor de força consome.</summary>
    public static string PoliticaJson { get; } =
        JsonSerializer.Serialize(Politica, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    public static bool IsStrongPassword(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length < ComprimentoMinimoDeSenha) return false;
        return !TemBaseObvia(value) && ComposicaoDeSenha.All(padrao => Regex.IsMatch(value, padrao));
    }

    /// <summary>
    /// Verdadeiro quando a senha é, ou se reduz a, uma base fraca conhecida.
    /// </summary>
    /// <remarks>
    /// A casca sai dos dígitos e símbolos, então trocas por leet ("S3nh4@2026" vira
    /// "snh") escapam de propósito: caçar leet é papel de uma lista de senhas
    /// vazadas, não de heurística caseira.
    /// </remarks>
    private static bool TemBaseObvia(string value)
    {
        var minuscula = value.ToLowerInvariant();
        if (BasesFracas.Contains(minuscula)) return true;

        var casca = new string(minuscula.Where(char.IsLetter).ToArray());
        return casca.Length > 0 && BasesFracas.Contains(casca);
    }

    /// <summary>Mensagem da regra de nome de pessoa, única para o atributo e para o controller.</summary>
    public static readonly string MensagemNomeDePessoa = FormattableString.Invariant(
        $"Informe um nome de pessoa com pelo menos {MinimoDeLetrasNoNome} letras, sem números.");

    /// <summary>
    /// Nome de pessoa: letras, espaços e a pontuação que aparece em nome próprio
    /// ("Ana-Maria", "D'Ávila", "João Jr."), com pelo menos 3 letras.
    /// </summary>
    /// <remarks>
    /// Diferente da regra de cliente (<see cref="CustomerNameAttribute"/>), que aceita
    /// dígitos porque razão social tem ("Empresa 3M Ltda"). Até a fase 18, o cadastro
    /// de usuário aceitava "12345" como nome completo — a única anotação do campo era
    /// [Required], nada contradizia — e a edição gravava o nome adulterado por cima do
    /// nome real, sem aviso nenhum.
    /// </remarks>
    public static bool IsPersonName(string? value)
    {
        if (value is not string s) return false;

        var nome = s.Trim();
        return nome.Length >= MinimoDeLetrasNoNome
            && nome.Count(char.IsLetter) >= MinimoDeLetrasNoNome
            && Regex.IsMatch(nome, @"^[\p{L} .'’\-]+$");
    }
}

/// <summary>
/// Política de senha no formato que a tela publica e o JavaScript consome.
/// </summary>
/// <param name="ComprimentoMinimo">Comprimento mínimo exigido.</param>
/// <param name="Composicao">Uma expressão regular por regra de composição.</param>
/// <param name="BasesFracas">Palavras que, sozinhas, reprovam a senha.</param>
public sealed record PoliticaDeSenha(
    int ComprimentoMinimo,
    IReadOnlyList<string> Composicao,
    IReadOnlyList<string> BasesFracas);

public sealed class UsernameAttribute : ValidationAttribute
{
    public UsernameAttribute() => ErrorMessage = "Usuário deve ter 4 a 20 caracteres, começar com letra e conter apenas letras, números, ponto ou underline.";
    public override bool IsValid(object? value) => value is string s && Regex.IsMatch(s, "^[A-Za-z][A-Za-z0-9._]{3,19}$");
}

public sealed class StrongPasswordAttribute : ValidationAttribute
{
    public StrongPasswordAttribute() => ErrorMessage = ValidationRules.MensagemSenhaForte;
    public override bool IsValid(object? value) => ValidationRules.IsStrongPassword(value as string);
}

public sealed class CpfCnpjAttribute : ValidationAttribute
{
    public CpfCnpjAttribute() => ErrorMessage = "CPF inválido — verifique os números digitados";
    public override bool IsValid(object? value) => string.IsNullOrWhiteSpace(value as string) || ValidationRules.IsCpfOrCnpj(value as string);
}

public sealed class BrazilianPhoneAttribute : ValidationAttribute
{
    public BrazilianPhoneAttribute() => ErrorMessage = "Telefone obrigatório com DDD válido.";
    public override bool IsValid(object? value)
    {
        var digits = ValidationRules.Digits(value as string);
        return digits.Length is 10 or 11 && digits[0..2] is var ddd && int.TryParse(ddd, out var n) && n is >= 11 and <= 99;
    }
}

/// <summary>
/// Nome de cliente: pessoa ("João da Silva") ou empresa ("Empresa 3M Ltda").
/// </summary>
/// <remarks>
/// A regra herdada aceitava só letras e espaços, o que recusava razão social de
/// verdade — o próprio seed tem "Maria Oliveira - Soluções Tech", com hífen. O
/// efeito no formulário era pior do que a recusa: um script no cliente apagava em
/// silêncio tudo que não fosse letra, então quem digitava "Empresa 3M Ltda" via o
/// campo virar "Empresa M Ltda" sem nenhum aviso e o cliente era gravado errado.
/// A validação passou a aceitar dígitos e a pontuação que aparece em nome de
/// empresa, continuando a exigir pelo menos 3 letras — quem digita "12345"
/// continua sendo recusado, agora com mensagem visível em vez de mutação muda.
/// </remarks>
public sealed class CustomerNameAttribute : ValidationAttribute
{
    public CustomerNameAttribute() => ErrorMessage = "Informe um nome com pelo menos 3 letras.";

    public override bool IsValid(object? value)
    {
        if (value is not string s) return false;

        var nome = s.Trim();
        return nome.Length >= 3
            && nome.Count(char.IsLetter) >= 3
            && Regex.IsMatch(nome, @"^[\p{L}\d .'&/,()\-]+$");
    }
}

/// <summary>
/// Nome de pessoa física: letras, espaços, ponto, apóstrofo e hífen, com pelo
/// menos 3 letras.
/// </summary>
/// <remarks>
/// Irmão de <see cref="PersonNameAttribute"/>. A regra de cliente
/// (<see cref="CustomerNameAttribute"/>) é mais larga de propósito — empresa tem
/// número no nome —, então as duas existem separadas em vez de uma servir às duas.
/// </remarks>
public sealed class PersonNameAttribute : ValidationAttribute
{
    public PersonNameAttribute() => ErrorMessage = ValidationRules.MensagemNomeDePessoa;

    public override bool IsValid(object? value) => ValidationRules.IsPersonName(value as string);
}
