namespace GestPro.Tests.Integration;

/// <summary>
/// Os testes de integração compartilham uma única instância da aplicação — e,
/// portanto, um único banco — e rodam em série. Sem isso, duas classes subiriam
/// dois hosts concorrentes, cada um tentando semear o mesmo banco ao mesmo
/// tempo, o que dispara violação de unicidade em <c>Users.Username</c>.
/// </summary>
[CollectionDefinition(nameof(IntegrationCollection), DisableParallelization = true)]
public class IntegrationCollection : ICollectionFixture<GestProWebAppFactory>
{
}
