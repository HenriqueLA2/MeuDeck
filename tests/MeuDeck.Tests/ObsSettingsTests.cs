using MeuDeck.Core.Obs;

namespace MeuDeck.Tests;

public sealed class ObsSettingsTests
{
    [Theory]
    [InlineData("""{"server_enabled":true,"server_port":4460,"auth_required":true,"server_password":"abc"}""", 4460, "abc")]
    [InlineData("""{"server_enabled":true,"server_port":4455,"auth_required":false,"server_password":"abc"}""", 4455, null)]
    [InlineData("""{"server_enabled":true}""", 4455, null)]
    [InlineData("""{"server_enabled":true,"server_port":4460,"campo_novo":{}}""", 4460, null)]
    public void Le_a_configuracao_das_versoes_novas_do_obs(string json, int port, string? password) =>
        Assert.Equal(new ObsSettings.Ready(port, password), ObsSettings.FromJson(json));

    [Fact]
    public void Le_a_configuracao_das_versoes_antigas_do_obs()
    {
        string[] ini = ["[General]", "ServerPort=1", "[OBSWebSocket]", "ServerEnabled=true", "ServerPort=4461", "ServerPassword=a=b", "[Outra]", "ServerPort=2"];
        Assert.Equal(new ObsSettings.Ready(4461, "a=b"), ObsSettings.FromIni(ini));
        Assert.IsType<ObsSettings.ServerDisabled>(ObsSettings.FromIni(["[OBSWebSocket]", "ServerEnabled=false"]));
        Assert.IsType<ObsSettings.ServerDisabled>(ObsSettings.FromIni(["[General]"]));
    }

    [Fact]
    public void Servidor_desligado_no_obs_e_reconhecido() =>
        Assert.IsType<ObsSettings.ServerDisabled>(ObsSettings.FromJson("""{"server_enabled":false,"server_password":"abc"}"""));

    [Theory]
    [InlineData("{ pela metade")]
    [InlineData("""{"server_enabled":"sim","server_port":"4455"}""")]
    [InlineData("[]")]
    public void Sem_o_obs_ou_com_arquivo_estragado_nao_falha(string content)
    {
        var folder = Directory.CreateTempSubdirectory("meudeck-obs-");
        Assert.IsType<ObsSettings.NotFound>(ObsSettings.Read(folder.FullName));
        var config = folder.CreateSubdirectory(Path.Combine("plugin_config", "obs-websocket"));
        File.WriteAllText(Path.Combine(config.FullName, "config.json"), content);
        Assert.IsType<ObsSettings.NotFound>(ObsSettings.Read(folder.FullName));
        folder.Delete(recursive: true);
    }

    [Fact]
    public void Senha_nao_aparece_ao_escrever_a_configuracao_em_um_registro() =>
        Assert.DoesNotContain("segredo", new ObsSettings.Ready(4455, "segredo").ToString());
}
