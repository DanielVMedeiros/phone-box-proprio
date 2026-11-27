# Sobre este fork

> **English summary.** This repository, [DanielVMedeiros/phone-box-proprio](https://github.com/DanielVMedeiros/phone-box-proprio),
> is an independent project based on [PhoneBox](https://github.com/ersinkoc/phonebox) by Ersin KOÇ. It is not
> affiliated with or endorsed by the original project. The code is used under the original
> [MIT license](../LICENSE), whose copyright notice is kept unchanged. Report problems with this fork here, not
> upstream. Builds, releases, the live demo and code signing mentioned in the README belong to the original project.

## O que é

Este repositório é um **projeto à parte**, mantido por [Daniel Medeiros](https://github.com/DanielVMedeiros), que
usa como base o [PhoneBox original](https://github.com/ersinkoc/phonebox), criado por Ersin KOÇ e pelos
contribuidores listados no [changelog](../CHANGELOG.md).

- **Não é o projeto oficial.** Não tem vínculo com o autor original nem endosso dele.
- **Licença:** o código original é distribuído sob a [licença MIT](../LICENSE). O aviso de copyright original
  continua no arquivo `LICENSE` e precisa acompanhar qualquer cópia ou versão derivada.
- **Histórico:** o histórico de commits do projeto original foi preservado. As mudanças deste fork aparecem como
  commits novos por cima dele.

## O que vem do projeto original e o que é deste fork

| Item | Onde fica |
|---|---|
| Código-base, widgets, agente, app Android/iOS | Projeto original, com as alterações listadas abaixo |
| Releases, instaladores, `winget`, Homebrew e APK publicados | **Projeto original**: os comandos de instalação do README baixam as versões oficiais, sem as mudanças deste fork |
| Demonstração ao vivo (`ersinkoc.github.io/phonebox`) | Projeto original (este fork não publica site) |
| Assinatura de código (SignPath), patrocinadores e histórico de estrelas | Projeto original |
| Problemas, sugestões e pull requests sobre as mudanças daqui | **Este repositório** |
| Vulnerabilidades do código original | [SECURITY.md](../SECURITY.md) do projeto original |

Para usar as mudanças deste fork, compile a partir do código-fonte (veja [DEVELOPMENT.md](DEVELOPMENT.md) e a seção
*Development* do [README](../README.md#development)).

## Mudanças deste fork

### Carregamento só do idioma ativo

No projeto original, o painel do celular e a página de configurações carregavam as traduções dos 23 idiomas em
toda abertura: cerca de 5 MB de JavaScript (`i18n.js` com dicionários embutidos, `locale-existing.js`,
`locale-zz-night.js` e os outros pacotes), para mostrar um idioma só. Em celulares antigos (Android 5 com WebView
Chromium 83), isso pesa no tempo de abertura.

Agora:

- Cada idioma tem **um único arquivo**, `android/app/src/main/assets/www/locale-<código>.js`, com todas as suas
  strings, entradas de catálogo e textos do painel.
- `i18n.js` tem só a lógica (cerca de 300 linhas). A página carrega `locale-en.js` (a reserva para qualquer chave
  faltando) e o `i18n.js` carrega **apenas o idioma ativo**: cerca de 76 KB + 150–260 KB em vez de cerca de 5 MB.
- Na abertura, o pacote do idioma ativo entra como script bloqueante, antes dos scripts da página, então a
  primeira tela já aparece traduzida.
- Ao trocar de idioma depois, o pacote novo é baixado sob demanda. O idioma atual fica na tela até o pacote chegar;
  então a janela recebe o evento `phonebox-language` e o painel e a página de configurações reaplicam o idioma.
- `PhoneBoxI18n.load(códigos?)` carrega idiomas explicitamente (todos, sem argumento). Os testes de interface usam
  isso para comparar idiomas.

A migração foi verificada assim: as tabelas finais de strings, catálogo e painel ficaram **idênticas** às do
carregamento antigo para os 23 idiomas.

Para editar ou adicionar uma tradução, altere o arquivo `locale-<código>.js` do idioma. Um idioma novo também
precisa da entrada em `LANGUAGES` no `i18n.js` e de `python tools/sync-locales.py`. O
`tools/check-release.py` confere se existe um pacote para cada idioma.

### Tema de cores personalizado

Em **Settings › Display › Theme**, a opção **Custom** (Personalizado) deixa escolher as cores do painel: fundo,
widgets, opacidade dos widgets, texto, texto secundário e bordas. Os seletores aparecem só com esse tema escolhido, e
a pré-visualização ao vivo mostra as cores antes de salvar. As cores ficam em `display.customTheme` no `config.json`
e são mantidas ao trocar de tema. Detalhes em [APPEARANCE.md](APPEARANCE.md#custom-theme).

### Atualizações automáticas desligadas

O agente original instala sozinho, a cada 6 horas, as versões publicadas no GitHub do projeto original (o agente e o
app do celular via USB). Aqui isso ficaria ruim: a versão oficial substituiria as mudanças deste fork. Por isso a
atualização automática está **sempre desligada**. O agente a desliga ao carregar as configurações, mesmo que um
arquivo antigo tenha `"updates": { "auto": true }`, e a página de configurações não mostra mais esse botão.
**Verificar agora** continua mostrando se o original tem versão nova. **Atualizar agora**, se usado, instala a
versão **oficial**, sem as mudanças daqui.

### Nada publicado ou acionado em nome do projeto original

Arquivos que só faziam sentido no repositório do autor foram removidos ou trocados:

- **Workflows removidos:** `pages.yml` (publicava a demonstração no GitHub Pages; aqui falhava porque este fork não
  publica site), `release.yml` e `sign-test.yml` (dependem das chaves de assinatura do autor). O `setup.yml` não roda
  mais toda semana, só em push e pull request que mexem nos instaladores. O build e os testes continuam a cada push.
- **Removidos:** `.github/FUNDING.yml` (botão de patrocínio do autor), `.github/dependabot.yml` (pull requests
  automáticos) e `packaging/winget` (manifestos publicados em nome do autor).
- **Pareamento por QR code:** o QR code agora é o link do próprio app, `phonebox://pair?...`, e não passa mais por uma
  página no site do autor. O app Android e o iOS só aceitam esse formato. A câmera do celular precisa oferecer abrir o
  link; se a sua não oferecer, use o Google Lens ou pareie pelo cabo USB.
- **Links:** o botão de baixar o app na janela de pareamento e os links das issues apontam para este repositório. O
  serviço de letras de música recebe o endereço deste repositório como identificação.

Continuam apontando para o original, de propósito: o aviso de copyright em `LICENSE` (exigido pela licença MIT), os
créditos e links da documentação e do changelog, e o nome de pacote `net.oxog.phonebox.*` (um identificador interno,
que não envia nada ao autor). **Verificar agora**, em Atualizações, consulta as versões do original.

## Como acompanhar o projeto original

O remoto `upstream` aponta para o projeto original (somente leitura):

```sh
git fetch upstream
git log --oneline HEAD..upstream/main   # o que o original tem de novo
git merge upstream/main                  # traz as novidades para este fork
```

Mudanças do original em traduções vêm no formato antigo (`i18n.js` com dicionários embutidos ou
`locale-existing.js`). Nesses casos, aplique as strings novas no `locale-<código>.js` correspondente antes de
concluir o merge.
