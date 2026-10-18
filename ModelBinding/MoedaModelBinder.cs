using GestPro.Formatting;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace GestPro.ModelBinding;

/// <summary>
/// Registra o binder de valores monetários no lugar do padrão.
/// </summary>
/// <remarks>
/// Cobre <see cref="decimal"/> e <see cref="decimal?"/> — os dois tipos usados
/// em dinheiro no sistema (preço de item, valor de pagamento, lançamento).
/// </remarks>
public sealed class MoedaModelBinderProvider : IModelBinderProvider
{
    public IModelBinder? GetBinder(ModelBinderProviderContext context)
    {
        var tipo = context.Metadata.ModelType;

        return tipo == typeof(decimal) || tipo == typeof(decimal?)
            ? new MoedaModelBinder()
            : null;
    }
}

/// <summary>
/// Lê um campo de valor usando <see cref="Moeda"/>, sem depender da cultura.
/// </summary>
public sealed class MoedaModelBinder : IModelBinder
{
    public Task BindModelAsync(ModelBindingContext contexto)
    {
        var resultado = contexto.ValueProvider.GetValue(contexto.ModelName);

        // Campo ausente do formulário: não é erro de conversão — quem decide se
        // era obrigatório é a validação do modelo.
        if (resultado == ValueProviderResult.None)
        {
            return Task.CompletedTask;
        }

        contexto.ModelState.SetModelValue(contexto.ModelName, resultado);

        var texto = resultado.FirstValue;
        var anulavel = contexto.ModelType == typeof(decimal?);

        if (string.IsNullOrWhiteSpace(texto))
        {
            if (anulavel)
            {
                contexto.Result = ModelBindingResult.Success(null);
                return Task.CompletedTask;
            }

            // Campo vazio em tipo obrigatório é erro, nunca zero silencioso: um
            // pagamento em branco não pode virar "R$ 0,00 registrado".
            contexto.ModelState.AddModelError(contexto.ModelName, "Informe um valor numérico.");
            return Task.CompletedTask;
        }

        if (Moeda.TentarLer(texto, out var valor))
        {
            contexto.Result = ModelBindingResult.Success(valor);
            return Task.CompletedTask;
        }

        contexto.ModelState.AddModelError(contexto.ModelName, "Informe um valor numérico válido.");
        return Task.CompletedTask;
    }
}
