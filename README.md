# AnkiCreateCardLLM

Sistema .NET 8 para criar cards no Anki a partir do ChatGPT no celular.

Neste desenho, o ChatGPT gera todo o conteudo do card. A API e o MCP apenas recebem os dados, montam os campos finais do Anki e salvam via AnkiConnect.

Fluxo:

```text
ChatGPT
  -> MCP Server HTTP
  -> ASP.NET Core Minimal API
  -> fila local, se o Anki estiver fechado
  -> AnkiConnect
  -> Anki Desktop
```

Importante: o AnkiConnect so funciona enquanto o Anki Desktop esta aberto. Para nao depender do Anki aberto no momento da chamada, a API possui uma fila offline: ela recebe o card, monta `Front`, `Back` e `Audio`, salva em disco e sincroniza automaticamente quando o Anki voltar a responder.

## Projetos

- `src/Api`: API privada com `X-Api-Key`.
- `src/Mcp`: MCP Server HTTP JSON-RPC em `/mcp`.
- `src/Application`: montagem do card, setup, duplicidade e validacao.
- `src/Infrastructure`: AnkiConnect e automacao do Anki no Windows.
- `src/Contracts`: DTOs compartilhados.
- `tests/AnkiCreateCardLLM.Tests`: testes unitarios sem dependencias externas.

## Requisitos

- .NET 8 SDK.
- Anki Desktop.
- Add-on AnkiConnect instalado.
- Uma chave propria para a API em `ANKI_AUTOMATION_API_KEY`.
- ffmpeg, para converter o audio da frase para MP3 compativel com AnkiWeb/iPhone.
- Docker Desktop, para rodar a API de forma persistente em container.
- ngrok, para expor a API local em uma URL publica HTTPS.

## Instalar AnkiConnect

1. Abra o Anki Desktop.
2. Va em `Tools > Add-ons > Get Add-ons`.
3. Instale o AnkiConnect com o codigo `2055492159`.
4. Reinicie o Anki.
5. Confirme que `http://127.0.0.1:8765` responde via AnkiConnect.

## Configuracao

O padrao ja vem em [src/Api/appsettings.json](src/Api/appsettings.json):

```json
{
  "Anki": {
    "DeckName": "English Vocabulary - Intermediate+",
    "ModelName": "English Vocabulary Sentence",
    "AnkiConnectUrl": "http://127.0.0.1:8765",
    "AnkiExecutablePath": "",
    "StartupTimeoutSeconds": 30,
    "OfflineQueueEnabled": true,
    "PendingQueuePath": "",
    "PendingSyncIntervalSeconds": 60,
    "SyncAfterCreate": true,
    "AudioFormat": "mp3",
    "FfmpegPath": "ffmpeg"
  }
}
```

Variavel recomendada no PowerShell:

```powershell
$env:ANKI_AUTOMATION_API_KEY="troque-esta-chave"
```

Para Docker/ngrok, copie o exemplo de ambiente:

```powershell
Copy-Item .env.example .env
```

Edite `.env`:

```text
ANKI_AUTOMATION_API_KEY=troque-esta-chave
ANKI_CONNECT_URL=http://127.0.0.1:8765
OFFLINE_QUEUE_ENABLED=true
PENDING_QUEUE_PATH=
PENDING_SYNC_INTERVAL_SECONDS=60
ANKI_SYNC_AFTER_CREATE=true
AUDIO_FORMAT=mp3
FFMPEG_PATH=ffmpeg
DECK_NAME=English Vocabulary - Intermediate+
MODEL_NAME=English Vocabulary Sentence
API_HOST_MODE=WindowsProcess
NGROK_DOMAIN=
OPENAPI_SERVER_URL=
```

Importante: quando a API roda em Docker e o AnkiConnect roda no Windows host, use:

```text
ANKI_CONNECT_URL=http://host.docker.internal:8765
```

Quando a API roda no Windows host com `API_HOST_MODE=WindowsProcess`, use:

```text
ANKI_CONNECT_URL=http://127.0.0.1:8765
```

## Executar API

```powershell
dotnet run --project src\Api\AnkiCreateCardLLM.Api.csproj --urls http://localhost:5080
```

## Rodar Persistente No Windows

Este modo mantem:

- API .NET rodando no Windows host ou em Docker na porta `5000`.
- ngrok expondo a API.
- tarefa do Windows iniciando tudo ao fazer login.
- fila local para aceitar cards mesmo com o Anki fechado.

Para automacao com Anki Desktop, prefira a API no Windows host com `API_HOST_MODE=WindowsProcess`. O Anki e um app de usuario; Windows Services rodam na session 0 e nao sao bons para abrir/interagir com UI.

### 1. Instalar Docker Desktop

Instale e abra o Docker Desktop. Confirme:

```powershell
docker version
docker compose version
```

### 2. Instalar ngrok

Instale o ngrok e configure seu token:

```powershell
ngrok config add-authtoken SEU_TOKEN
```

No plano free do ngrok, deixe `NGROK_DOMAIN` vazio. O script vai iniciar:

```powershell
ngrok http http://localhost:5000
```

e mostrar a URL publica aleatoria gerada.

Se voce tiver dominio reservado/dev domain no ngrok, configure `NGROK_DOMAIN`, por exemplo:

```text
SEU_DOMINIO.ngrok-free.app
```

Nesse caso, o comando usado pelo script e:

```powershell
ngrok http --domain=SEU_DOMINIO.ngrok-free.app http://localhost:5000
```

Se sua conta free retornar `ERR_NGROK_313`, o script faz fallback automatico para URL aleatoria. Ainda assim, no plano free, prefira remover `NGROK_DOMAIN` do `.env` ou deixar vazio para evitar a tentativa inicial com dominio fixo.

Tambem ha um exemplo em [ngrok.yml.example](ngrok.yml.example).

### 3. Rodar Manualmente

Com `.env` configurado:

```powershell
.\scripts\start-anki-automation.ps1
```

Para forcar a API fora do Docker:

```powershell
.\scripts\start-anki-automation.ps1 -ApiHostMode WindowsProcess
```

No modo `WindowsProcess`, o script cria automaticamente a tarefa agendada interativa `AnkiCreateCardLLMOpenAnki`. A API usa essa tarefa para abrir o Anki na sessao do seu usuario quando o AnkiConnect estiver offline. Isso evita a limitacao de processos/servicos em background tentando abrir UI diretamente.

O script:

- carrega `.env`;
- cria a tarefa interativa `AnkiCreateCardLLMOpenAnki`, se necessario;
- se `OFFLINE_QUEUE_ENABLED=false`, abre o Anki Desktop se ele nao estiver aberto e espera o AnkiConnect;
- se `OFFLINE_QUEUE_ENABLED=true`, nao abre o Anki no startup e deixa cards pendentes ate o Anki abrir;
- executa `docker compose up -d --build api`;
- ou inicia a API publicada em `.publish\api-windows`, se `API_HOST_MODE=WindowsProcess`;
- valida `GET /health`; `GET /anki/health` vira diagnostico quando a fila offline esta habilitada;
- inicia o ngrok com `NGROK_DOMAIN` somente depois da API local estar saudavel;
- se `NGROK_DOMAIN` estiver vazio, inicia ngrok com URL aleatoria do plano free;
- se `NGROK_DOMAIN` estiver preenchido mas o ngrok retornar `ERR_NGROK_313`, faz fallback automatico para URL aleatoria;
- se o ngrok ja estiver rodando, verifica se ele usa o dominio correto e reinicia se necessario;
- valida `GET /health` pela URL publica;
- em caso de falha, mostra logs do container `api` e logs do ngrok;
- exibe a URL publica e o OpenAPI publico.

Para parar:

```powershell
.\scripts\stop-anki-automation.ps1
```

Por padrao, esse script nao fecha o Anki. Para fechar tambem:

```powershell
.\scripts\stop-anki-automation.ps1 -StopAnki
```

### 4. Inicializacao Automatica No Login

Opcao recomendada: uma tarefa de login que executa toda a automacao:

```powershell
.\scripts\install-windows-startup-task.ps1 -ApiHostMode WindowsProcess
```

A tarefa executa:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File .\scripts\start-anki-automation.ps1
```

Por padrao ela inicia 30 segundos depois do login, para dar tempo de rede, Docker Desktop e ngrok ficarem disponiveis. Para iniciar imediatamente apos instalar:

```powershell
.\scripts\install-windows-startup-task.ps1 -ApiHostMode WindowsProcess -RunNow
```

Comandos uteis:

```powershell
Start-ScheduledTask -TaskName "AnkiCreateCardLLMAutomation"
Get-ScheduledTaskInfo -TaskName "AnkiCreateCardLLMAutomation"
.\scripts\uninstall-windows-startup-task.ps1
```

Para instalar somente a API como processo Windows no login:

```powershell
.\scripts\install-windows-api-task.ps1
Start-ScheduledTask -TaskName "AnkiCreateCardLLMApi"
```

Para remover:

```powershell
.\scripts\uninstall-windows-api-task.ps1
```

Para instalar/remover apenas a tarefa que abre o Anki:

```powershell
.\scripts\install-anki-launch-task.ps1
.\scripts\uninstall-anki-launch-task.ps1
```

### 4.1. Windows Service Opcional

Tambem existe suporte a Windows Service:

```powershell
.\scripts\install-windows-api-service.ps1
```

Antes de iniciar o servico, configure variaveis de ambiente em nivel Machine em um PowerShell administrador:

```powershell
[Environment]::SetEnvironmentVariable('ANKI_AUTOMATION_API_KEY', 'sua-chave', 'Machine')
[Environment]::SetEnvironmentVariable('ANKI_CONNECT_URL', 'http://127.0.0.1:8765', 'Machine')
[Environment]::SetEnvironmentVariable('DECK_NAME', 'English Vocabulary - Intermediate+', 'Machine')
[Environment]::SetEnvironmentVariable('MODEL_NAME', 'English Vocabulary Sentence', 'Machine')
```

Depois:

```powershell
Start-Service AnkiCreateCardLLMApi
```

Aviso importante: Windows Service pode manter a API viva, mas nao e recomendado para abrir o Anki Desktop automaticamente. Para isso, use tarefa agendada como usuario logado.

Para remover:

```powershell
.\scripts\uninstall-windows-api-service.ps1
```

### 5. Testar Endpoint Publico

Local:

```powershell
curl http://localhost:5000/health
curl -H "X-Api-Key: troque-esta-chave" http://localhost:5000/anki/health
```

Publico via ngrok:

```powershell
curl https://SEU_DOMINIO.ngrok-free.app/health
curl -H "X-Api-Key: troque-esta-chave" https://SEU_DOMINIO.ngrok-free.app/anki/health
```

OpenAPI publico:

```text
https://URL_GERADA_PELO_NGROK/swagger/v1/swagger.json
```

### 6. Custom GPT Action

No Custom GPT Action, importe:

```text
https://URL_GERADA_PELO_NGROK/swagger/v1/swagger.json
```

Configure a autenticacao como API Key:

```text
Header: X-Api-Key
Value:  troque-esta-chave
```

O campo `servers` do OpenAPI vem da URL usada para acessar o Swagger. Se voce tiver dominio fixo, tambem pode definir:

```text
OPENAPI_SERVER_URL=https://SEU_DOMINIO.ngrok-free.app
```

## Swagger / OpenAPI

Com a API rodando, acesse:

```text
http://localhost:5080/swagger
```

Documento OpenAPI:

```text
http://localhost:5080/swagger/v1/swagger.json
```

No Swagger UI, clique em `Authorize` e informe o valor de `ANKI_AUTOMATION_API_KEY`. A UI envia essa chave no header:

```http
X-Api-Key: <sua-chave>
```

Para importar o OpenAPI em ChatGPT Actions, o JSON precisa conter `servers` com uma URL publica HTTPS. Configure a URL publica da API, por exemplo a URL do Cloudflare Tunnel:

```powershell
$env:OpenApi__ServerUrl="https://sua-url.trycloudflare.com"
dotnet run --project src\Api\AnkiCreateCardLLM.Api.csproj --urls http://localhost:5080
```

Para Actions, exponha a API, nao o MCP:

```powershell
cloudflared tunnel --url http://localhost:5080
```

Depois importe no ChatGPT Actions:

```text
https://sua-url.trycloudflare.com/swagger/v1/swagger.json
```

Nao use `localhost` no `servers` para Actions; o ChatGPT precisa acessar uma URL publica.

Testes rapidos:

```powershell
curl http://localhost:5080/health
curl -H "X-Api-Key: troque-esta-chave" http://localhost:5080/anki/health
curl -X POST http://localhost:5080/anki/setup -H "X-Api-Key: troque-esta-chave"
```

Criar card pela API:

```powershell
curl -X POST http://localhost:5080/anki/card `
  -H "X-Api-Key: troque-esta-chave" `
  -H "Content-Type: application/json" `
  -d "{\"targetWord\":\"figure out\",\"sentence\":\"I can't figure out what's causing this issue.\",\"translation\":\"descobrir, entender, resolver\",\"explanation\":\"Usado quando alguem tenta compreender ou solucionar algo.\",\"sentenceTranslation\":\"Nao consigo descobrir o que esta causando este problema.\"}"
```

## Endpoints da API

- `GET /health`: health da API.
- `GET /anki/health`: verifica AnkiConnect e tenta iniciar o Anki se necessario.
- `POST /anki/setup`: cria deck e note type se nao existirem.
- `POST /anki/card`: cria um card a partir do conteudo completo.
- `POST /anki/cards`: cria varios cards a partir do conteudo completo.
- `POST /anki/search`: busca notes por query Anki.
- `GET /anki/pending`: lista cards pendentes na fila offline.
- `POST /anki/sync`: tenta sincronizar a fila offline com o Anki.
- `POST /anki/delete`: remove um note por id.

Todos os endpoints `/anki/*` exigem:

```http
X-Api-Key: <ANKI_AUTOMATION_API_KEY>
```

## Fila Offline

Com `OFFLINE_QUEUE_ENABLED=true`, `POST /anki/card` e `POST /anki/cards` nao falham quando o Anki esta fechado. A resposta vem com:

```json
{
  "created": false,
  "queued": true,
  "message": "Anki is unavailable. Card queued for later sync. PendingId: ..."
}
```

A fila padrao fica em:

```text
<pasta-da-api>/data/pending-cards.json
```

No Docker, a fila e persistida em:

```text
./data/pending-cards.json
```

Quando quiser gravar os pendentes no Anki:

1. Abra o Anki Desktop.
2. Confirme que o AnkiConnect esta ativo.
3. Aguarde a sincronizacao automatica ou chame:

```powershell
curl -X POST http://localhost:5000/anki/sync -H "X-Api-Key: troque-esta-chave"
```

Para listar pendentes:

```powershell
curl -H "X-Api-Key: troque-esta-chave" http://localhost:5000/anki/pending
```

## Payload de criacao

`POST /anki/card` recebe:

```json
{
  "targetWord": "figure out",
  "sentence": "I can't figure out what's causing this issue.",
  "translation": "descobrir, entender, resolver",
  "explanation": "Usado quando alguem tenta compreender ou solucionar algo.",
  "sentenceTranslation": "Nao consigo descobrir o que esta causando este problema."
}
```

`POST /anki/cards` recebe:

```json
{
  "cards": [
    {
      "targetWord": "come across",
      "sentence": "I came across a useful debugging tip yesterday.",
      "translation": "encontrar por acaso",
      "explanation": "Usado quando voce encontra algo sem estar procurando diretamente.",
      "sentenceTranslation": "Encontrei por acaso uma dica util de depuracao ontem."
    }
  ]
}
```

## Formato do card no Anki

Deck:

```text
English Vocabulary - Intermediate+
```

Model:

```text
English Vocabulary Sentence
```

Campos:

- `TargetWord`
- `Front`
- `Back`
- `Audio`

A API monta `Front` automaticamente com o audio da frase e a frase em HTML:

```html
[sound:anki-english-figure-out-xxxxxxxxxxxx.mp3]<br><br>I can't <b>figure out</b> what's causing this issue.
```

A API gera um arquivo `.mp3` da frase, envia esse arquivo para a midia do Anki com `storeMediaFile`, chama `sync` para enviar a midia ao AnkiWeb/iPhone e monta `Audio` como:

```text
[sound:anki-english-figure-out-xxxxxxxxxxxx.mp3]
```

O formato padrao e `mp3`, porque e o mais compativel com AnkiWeb, Safari/iPhone e AnkiMobile. Para gerar MP3, instale `ffmpeg` no Windows ou use o Dockerfile incluido, que ja instala `ffmpeg`. Se precisar voltar ao comportamento antigo, defina `AUDIO_FORMAT=wav`.

O template do note type renderiza o campo `Front`:

```html
{{Front}}
```

A API monta `Back` com:

```text
targetWord<br><br>translation<br><br>explanation<br><br>sentenceTranslation
```

## Duplicidade

Antes de adicionar, o servico consulta o AnkiConnect com `findNotes` e nao cria card se encontrar:

- mesmo `TargetWord`;
- ou mesma frase no campo `Front`.

## Executar MCP

Em outro terminal:

```powershell
$env:ANKI_AUTOMATION_API_KEY="troque-esta-chave"
$env:ANKI_API_BASE_URL="http://localhost:5080"
dotnet run --project src\Mcp\AnkiCreateCardLLM.Mcp.csproj --urls http://localhost:5081
```

Health:

```powershell
curl http://localhost:5081/health
```

Chamada MCP manual:

```powershell
curl -X POST http://localhost:5081/mcp -H "Content-Type: application/json" -d "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"create_card\",\"arguments\":{\"targetWord\":\"figure out\",\"sentence\":\"I can't figure out what's causing this issue.\",\"translation\":\"descobrir, entender, resolver\",\"explanation\":\"Usado quando alguem tenta compreender ou solucionar algo.\",\"sentenceTranslation\":\"Nao consigo descobrir o que esta causando este problema.\"}}}"
```

Ferramentas MCP:

- `create_card`
- `create_cards`
- `search_cards`
- `delete_card`
- `health`

## Configurar MCP no ChatGPT

1. Rode a API e o MCP localmente.
2. Exponha o MCP com Cloudflare Tunnel.
3. No ChatGPT, adicione um conector MCP remoto apontando para a URL publica `/mcp`.
4. Peça algo como: `Adicione a expressao "figure out" ao meu Anki`.
5. O ChatGPT deve chamar `create_card` com `targetWord`, `sentence`, `translation`, `explanation` e `sentenceTranslation`.

## Cloudflare Tunnel

Instale o `cloudflared` e rode:

```powershell
cloudflared tunnel --url http://localhost:5081
```

Use a URL gerada com o caminho `/mcp`, por exemplo:

```text
https://sua-url.trycloudflare.com/mcp
```

Para producao, crie um tunnel nomeado:

```powershell
cloudflared tunnel create anki-mcp
cloudflared tunnel route dns anki-mcp anki-mcp.seudominio.com
cloudflared tunnel run anki-mcp
```

Exemplo de `config.yml`:

```yaml
tunnel: anki-mcp
credentials-file: C:\Users\seu-usuario\.cloudflared\<tunnel-id>.json
ingress:
  - hostname: anki-mcp.seudominio.com
    service: http://localhost:5081
  - service: http_status:404
```

## Docker opcional

```powershell
$env:ANKI_AUTOMATION_API_KEY="troque-esta-chave"
docker compose up --build
```

Com compose, a API fica em:

```text
http://localhost:5000
```

Observacoes:

- Em Docker, a API chama o AnkiConnect no Windows host via `host.docker.internal:8765`.
- Com `OFFLINE_QUEUE_ENABLED=true`, o script nao precisa abrir o Anki antes de subir a API.
- Os cards criados enquanto o Anki esta fechado ficam em `./data/pending-cards.json`.
- Se o AnkiConnect nao responder, confira se o add-on esta instalado e se o Anki esta desbloqueado no firewall.
- A geracao de audio local usa Windows SAPI quando a API roda no Windows host.
- Em Docker Linux, a imagem instala `espeak-ng` e `ffmpeg`, gera um WAV temporario, converte para `.mp3` e envia o arquivo para o Anki via `storeMediaFile`.

## Testes

```powershell
dotnet build AnkiCreateCardLLM.sln
dotnet run --project tests\AnkiCreateCardLLM.Tests\AnkiCreateCardLLM.Tests.csproj
```

Cobertura atual:

- montagem de `Front`, `Back` e `Audio`;
- validacoes;
- fluxo AnkiConnect simulado;
- duplicidade;
- busca e remocao.

## Troubleshooting

`401 Invalid API key`

Confira `ANKI_AUTOMATION_API_KEY` e o header `X-Api-Key`.

`AnkiConnect is offline`

Com `OFFLINE_QUEUE_ENABLED=true`, criar cards ainda deve funcionar e retornar `queued: true`. Abra o Anki Desktop depois e chame `POST /anki/sync`, ou aguarde o worker sincronizar.

Se voce precisa criar diretamente no Anki sem fila, defina `OFFLINE_QUEUE_ENABLED=false`, abra o Anki Desktop, confirme que o add-on AnkiConnect esta instalado e teste `http://127.0.0.1:8765`.

`Sentence must contain TargetWord exactly`

A frase enviada precisa conter o texto de `targetWord` para a API aplicar o negrito somente na palavra-alvo.

`Card nao aparece no deck`

Verifique `GET /anki/pending`. Se o card estiver pendente, o Anki estava fechado/offline quando ele foi criado. Abra o Anki e chame `POST /anki/sync`. Se nao estiver pendente, confira o deck configurado, confirme se nao era duplicado e procure pelo campo `TargetWord`.

`MCP chama a API mas falha`

Confirme `ANKI_API_BASE_URL`, `ANKI_AUTOMATION_API_KEY` no processo do MCP e se a API esta rodando.
