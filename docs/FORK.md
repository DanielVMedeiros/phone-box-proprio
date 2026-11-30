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

### Widgets para jogos

Quatro widgets novos, no editor de páginas (categorias **Computer** e **Control Deck**):

| Widget | O que mostra | O que precisa |
|---|---|---|
| **Game launcher** (Lançador de jogos) | Os jogos instalados da Steam, da Epic e da Riot, mais os que você adicionar à mão (`Nome=C:\Jogos\jogo.exe`), numa grade com capa ou ícone. Um toque abre o jogo. | Nada: lê os arquivos das próprias lojas. Abrir jogos pelo celular vem **desligado**; ligue em "Let the phone start games" no widget. |
| **Game mode** (Modo jogo) | Um botão: fecha os apps da lista (Docker, Ollama, Teams…) e troca o plano de energia. Outro toque volta o plano e reabre os apps. | Ligar pelo celular vem **desligado**; ligue em "Let the phone switch Game mode". Os apps primeiro recebem o pedido de fechar, como no X da janela, e só são encerrados se não fecharem em 5 s. Processos do sistema são protegidos. |
| **Connection quality** (Qualidade da conexão) | Ping, jitter e perda de pacotes de até 6 servidores (`Nome=host`), com gráfico dos últimos 2 minutos. | Nada. Os servidores vêm das opções do widget, e o agente só mede enquanto algum celular mostra o widget. |
| **Game performance** (Desempenho do jogo) | FPS, 1% low e tempo de quadro do jogo em primeiro plano, mais uso e temperatura de CPU e GPU. | O **PresentMon** da Intel (veja abaixo). As temperaturas precisam do LibreHardwareMonitor, como nos outros widgets. |

O Discord não deixa apps de terceiros mudarem o seu status, então o Modo jogo não liga o "não perturbe" do Discord.

#### Configurar o PresentMon (para o widget de FPS)

O Windows não tem uma forma pública de ler o FPS de um jogo. O PresentMon é a ferramenta gratuita e de código
aberto da Intel que os fabricantes de placas de vídeo usam para isso.

1. Baixe o executável de console em <https://github.com/GameTechDev/PresentMon/releases> (o arquivo
   `PresentMon-<versão>-x64.exe`) e coloque em `%LOCALAPPDATA%\PhoneBox-proprio	ools\`. O agente também procura no
   `PATH`, nos pacotes do WinGet e na pasta de instalação da Intel; ou indique o caminho na opção do widget.
2. O PresentMon lê os quadros por um rastreamento de desempenho do Windows, que exige permissão. Sem rodar o agente
   como administrador, adicione o seu usuário ao grupo **Usuários de log de desempenho** (*Performance Log Users*).
   Abra um PowerShell **como administrador** e rode:
   ```powershell
   Add-LocalGroupMember -SID S-1-5-32-559 -Member $env:USERNAME
   ```
   Depois **saia da conta do Windows e entre de novo** (ou reinicie), para a permissão valer.
3. Abra um jogo: o widget mostra o FPS do jogo que estiver em primeiro plano. O PresentMon só roda enquanto algum
   celular mostra o widget e é encerrado 30 s depois.

### Sem atualizações

O agente original procura, a cada 6 horas, as versões publicadas no GitHub do projeto original e as instala (o agente
e o app do celular via USB). Aqui isso substituiria as mudanças deste fork, então foi tudo removido:

- o agente **não consulta mais o GitHub** em busca de versões, nem em segundo plano;
- a página de configurações não tem mais o cartão **Atualizações** (Verificar agora / Atualizar agora) nem o botão
  de atualização no cabeçalho;
- o botão **Instalar o app no celular**, que baixava o APK das releases do original, também saiu. Para instalar ou
  atualizar o app, compile o APK deste repositório e instale com `adb install -r` (veja DEVELOPMENT.md);
- as rotas `/api/update/check`, `/api/update/apply` e `/api/phone/install` deixaram de existir. `/api/update` só
  informa as versões instaladas.

Uma configuração antiga com `"updates": { "repo": "ersinkoc/phonebox" }` passa a apontar para este fork ao carregar.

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
que não envia nada ao autor).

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
