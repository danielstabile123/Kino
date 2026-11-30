# Kino — Gestão Financeira e Logística

Aplicativo Android para pequenas transportadoras: **controle de caixa e dívidas, frota e manutenção, viagens com
hodômetro, operação offline com sincronização, dashboards de lucro/custo por km e controle de acesso por perfil**.

| | |
|---|---|
| **App** | .NET MAUI 10 (C#), Android 5.0+ (API 21) |
| **API** | ASP.NET Core 10 (minimal API) · Entity Framework Core · SQLite |
| **Segurança** | JWT (HS256) · senhas com BCrypt · RBAC (Admin / Motorista) aplicado no backend |
| **Offline** | Cache local de leituras + fila de operações (padrão *Outbox*) com envio idempotente |
| **Gráficos** | Microsoft.Maui.Graphics (desenho próprio, sem bibliotecas pagas) |
| **Testes** | xUnit + WebApplicationFactory (16 testes de integração da API) |

> Documentação para entrega: [`docs/Entrega-Final.pdf`](docs/Entrega-Final.pdf) (relatório + manual) · [`docs/Relatorio-Executivo.pdf`](docs/Relatorio-Executivo.pdf) ·
> [`docs/Manual-do-Usuario.pdf`](docs/Manual-do-Usuario.pdf) · [`docs/Roteiro-Video.md`](docs/Roteiro-Video.md)

---

## Sumário
1. [Funcionalidades](#funcionalidades)
2. [Arquitetura](#arquitetura)
3. [Estrutura do repositório](#estrutura-do-repositório)
4. [Executar em desenvolvimento](#executar-em-desenvolvimento)
5. [Gerar o APK e instalar em um celular Android físico](#gerar-o-apk-e-instalar-em-um-celular-android-físico)
6. [Testes automatizados](#testes-automatizados)
7. [API — endpoints](#api--endpoints)
8. [Regras de negócio](#regras-de-negócio)
9. [Publicação em nuvem (opcional)](#publicação-em-nuvem-opcional)
10. [Solução de problemas](#solução-de-problemas)

---

## Funcionalidades

| Módulo | O que faz | Perfil |
|---|---|---|
| **Autenticação / RBAC** | Login com e-mail e senha → JWT (8 h). Sessão salva no aparelho (abre sem internet). Menu muda por perfil; o backend devolve `403` para rotas proibidas. | Todos |
| **Caixa** | Lançamentos de entrada/saída, pendente/pago, baixa com data, filtros, saldo atual e projeção. | Admin |
| **Dívidas** | Financiamento gera N parcelas mensais **em uma transação** (rollback se falhar); progresso e valor de quitação. | Admin |
| **Frota e manutenção** | Veículos com hodômetro e intervalo de revisão; alerta de revisão; manutenção vira despesa no caixa e atualiza o hodômetro; custo/km por veículo. | Admin |
| **Viagens e hodômetro** | Admin cria a viagem (frete vira "a receber"). Motorista **abre** informando o km inicial e **fecha** com o km final; o sistema valida e calcula km rodados. Despesas da viagem (combustível, pedágio…). | Admin e Motorista |
| **Offline** | Leituras em cache; abrir/fechar viagem, despesas, lançamentos e baixas entram numa fila local e são enviados quando a conexão volta. | Todos |
| **Dashboards de BI** | Lucro, margem, receitas × despesas por mês (gráfico interativo), **custo/receita/lucro por km**, despesas por categoria, desempenho por veículo, a receber/a pagar. | Admin |
| **Potes** | Divisão sugerida do lucro em "potes" (pró-labore, reinvestimento, reserva de manutenção, impostos…), com percentuais configuráveis via API. | Admin |

Contas de demonstração (fictícias, criadas automaticamente):

| Perfil | E-mail | Senha |
|---|---|---|
| Admin (gestor/financeiro) | `admin@kino.com` | `admin123` |
| Motorista | `motorista@kino.com` | `motorista123` |

O seed também cria 3 veículos, ~6 meses de viagens, despesas, manutenções e um financiamento, para os gráficos
terem dados. Para trocar as senhas: `Seed:AdminPassword` / `Seed:DriverPassword` (user-secrets ou variável de ambiente).
Para iniciar com o banco vazio (sem histórico): `Seed:DemoData=false`.

---

## Arquitetura

```
┌──────────── App Android (.NET MAUI) ─────────────┐        ┌────────── API (ASP.NET Core) ──────────┐
│ Pages (C# Markup)  ── Shell: TabBar + PushAsync  │  HTTPS │ Endpoints (minimal API, por módulo)     │
│   │                                              │  JSON  │   Auth · Cadastros · Movimentações ·    │
│ Services                                         │ ─────► │   Dívidas · Saldo · Viagens · Frota ·   │
│   ApiClient  (JWT, cache de leitura)             │  JWT   │   Dashboard/Potes                        │
│   SyncService (fila Outbox, FIFO, retry)         │ ◄───── │ Regras/validação (Support.cs)           │
│   LocalStore (arquivos JSON no AppDataDirectory) │        │ EF Core (KinoDb) ─► SQLite (data/kino.db)│
└──────────────────────────────────────────────────┘        └─────────────────────────────────────────┘
```

- **App — arquitetura em camadas (UI → Serviços → API).** As telas são escritas em *C# Markup* (sem XAML) e herdam de
  `KinoPage`, que padroniza carregamento, "puxar para atualizar" e a faixa de modo offline. Toda comunicação passa
  pelos serviços: `ApiClient` (gateway HTTP + sessão), `SyncService` (sincronização) e `LocalStore` (persistência local).
  Não adotamos MVVM completo (ViewModels + bindings) por prazo — veja a análise no relatório.
- **Navegação:** `Shell` com `TabBar` montada conforme o perfil (Admin: Painel, Viagens, Financeiro, Frota, Perfil;
  Motorista: Início, Viagens, Perfil) e pilha de navegação (`Navigation.PushAsync`) para detalhes e formulários.
- **API — Minimal API em camadas leves:** endpoints agrupados por módulo, regras de validação centralizadas, EF Core
  com *check constraints* no banco (valor > 0, status × data de pagamento, km final ≥ km inicial), valores em centavos.

### Persistência offline e sincronização
1. **Leituras (cache):** cada `GET` bem-sucedido é salvo em `AppDataDirectory/cache/` (por usuário). Sem conexão, o app
   mostra a última cópia e exibe a faixa "Sem conexão — dados salvos em dd/MM HH:mm".
2. **Escritas (Outbox):** abrir/fechar viagem, despesas de viagem, lançamentos e baixas tentam a API; se não houver
   rede, vão para `outbox.json` (gravação atômica) **na ordem em que foram feitas**. A tela já mostra o efeito
   (ex.: viagem "Em andamento ⏳ aguardando sincronização").
3. **Quando sincroniza:** ao voltar a conexão (`Connectivity.ConnectivityChanged`), ao reabrir o app, a cada 30 s se
   houver pendências, ao puxar para atualizar e no botão *Sincronizar agora* (aba Perfil).
4. **Sem duplicidade:** lançamentos levam um `clientRef` (GUID gerado no celular, índice único no banco); os endpoints
   de km são idempotentes (reenviar o mesmo km devolve `200`).
5. **Conflitos:** o servidor é a fonte da verdade. Se recusar (ex.: km menor que o hodômetro), o item fica marcado com
   o motivo na aba Perfil para o usuário descartar/refazer. Erros de rede/5xx mantêm o item na fila.

---

## Estrutura do repositório

```
Kino.slnx                 solução (Visual Studio 2022 17.13+ / VS 2026)
Kino.Api/                 API REST
  Endpoints/              Auth, Cadastros, Movimentacoes, Dividas, Saldo, Viagens, Frota, Dashboard
  Models.cs  Support.cs   entidades/DbContext · validações e DTOs
  Seed.cs                 dados de demonstração
  Dockerfile              imagem para publicação em nuvem (opcional)
Kino.app/                 app .NET MAUI (Android)
  Pages/                  telas (Login, Painel, Viagens, Financeiro, Frota, Perfil…)
  Services/               ApiClient, SyncService, LocalStore
  UI/                     componentes visuais e gráficos
  Models/                 DTOs
Kino.Tests/               testes de integração (xUnit)
docs/                     relatório, manual (HTML → PDF), roteiro do vídeo e capturas
```

---

## Executar em desenvolvimento

### Pré-requisitos
- **.NET SDK 10** — `dotnet --list-sdks`
- **Workload MAUI Android** — `dotnet workload install maui-android`
- **Android SDK** (vem com o Android Studio ou com o Visual Studio) e **JDK 21** (Microsoft OpenJDK 21).
  *O JDK 25 que acompanha versões novas do Android Studio **não** é aceito pelo .NET Android.*
- Opcional: Visual Studio 2022/2026 com a carga "Desenvolvimento para .NET Multi-Platform App UI".

### 1) Subir a API
```powershell
cd Kino.Api
dotnet user-secrets set "Jwt:Secret" "troque-por-um-texto-aleatorio-com-mais-de-32-caracteres"
dotnet run --launch-profile lan        # escuta em http://0.0.0.0:5000 (aceita conexões do celular na rede)
```
- Perfil `http` escuta só em `localhost:5000` (bom para emulador).
- O banco é criado em `Kino.Api/data/kino.db` com os dados de demonstração. **Para recriar do zero**, apague a pasta
  `data/` (necessário também ao atualizar de uma versão antiga do projeto, pois o schema mudou).
- Teste: abra `http://localhost:5000/health` → `{"status":"ok"}`. O arquivo `Kino.Api.http` tem exemplos de chamadas.

### 2) Rodar o app
**Visual Studio:** defina `Kino.app` como projeto de inicialização, escolha o emulador/celular e pressione F5.

**Linha de comando (celular conectado via USB com depuração ativa):**
```powershell
cd Kino.app
dotnet build -t:Run -f net10.0-android `
  -p:AndroidSdkDirectory="$env:LOCALAPPDATA\Android\Sdk" `
  -p:JavaSdkDirectory="C:\caminho\para\jdk-21"
```
> Se o Visual Studio já estiver configurado (Ferramentas › Opções › Xamarin › Configurações do Android), os parâmetros
> `AndroidSdkDirectory`/`JavaSdkDirectory` são dispensáveis.

**Testar sem celular/emulador (versão Windows do app):** útil em PCs sem Hyper-V, onde o emulador Android não roda.
```powershell
dotnet workload install maui-windows     # uma vez
cd Kino.app
dotnet build -t:Run -f net10.0-windows10.0.19041.0
```
Com a API rodando (perfil `http`), o app Windows já usa `http://localhost:5000`. No VS Code há tasks prontas em
**Terminal › Run Task…** ("Kino: rodar API" e "Kino: abrir app no Windows"). O alvo Windows só existe ao compilar no
Windows; para gerar o APK continue usando `-f net10.0-android`.

**Endereço da API no app:** na tela de login toque em **⚙ Configurar servidor**:
- Emulador Android: `http://10.0.2.2:5000` (padrão automático);
- Celular físico na mesma rede Wi-Fi: `http://IP-DO-COMPUTADOR:5000` (descubra o IP com `ipconfig`, linha "Endereço IPv4");
- API na nuvem: a URL pública do serviço.

Toque em **Testar conexão** antes de entrar. Se falhar no celular físico, libere a porta no firewall do Windows
(PowerShell como administrador):
```powershell
New-NetFirewallRule -DisplayName "Kino API 5000" -Direction Inbound -Protocol TCP -LocalPort 5000 -Action Allow -Profile Private
```

---

## Gerar o APK e instalar em um celular Android físico

### 1) Gerar o pacote `.apk` (Release)
```powershell
cd Kino.app
dotnet build -f net10.0-android -c Release `
  -p:AndroidSdkDirectory="$env:LOCALAPPDATA\Android\Sdk" -p:JavaSdkDirectory="C:\caminho\para\jdk-21"
```
O arquivo instalável fica em:
`Kino.app\bin\Release\net10.0-android\com.kino.gestao-Signed.apk`

> Sem configuração de chave, o pacote é assinado com a chave de depuração do Android (suficiente para instalar por
> fora da loja). Para assinar com chave própria (recomendado para distribuição):
> ```powershell
> & "C:\caminho\para\jdk-21\bin\keytool.exe" -genkeypair -v -keystore kino.keystore -alias kino -keyalg RSA -keysize 2048 -validity 10000
> dotnet build -f net10.0-android -c Release -p:AndroidKeyStore=true `
>   -p:AndroidSigningKeyStore=kino.keystore -p:AndroidSigningKeyAlias=kino `
>   -p:AndroidSigningKeyPass=env:KINO_KEY_PASS -p:AndroidSigningStorePass=env:KINO_KEY_PASS
> ```
> (defina `$env:KINO_KEY_PASS` antes; **nunca** versione o `.keystore` nem a senha.)

No Visual Studio: configuração **Release** › selecione o dispositivo **Android** › menu **Compilar › Compilar Kino.app** (o APK sai na mesma pasta).

### 2) Instalar no celular — opção A: cabo USB (adb)
1. No celular: **Configurações › Sobre o telefone** › toque 7× em **Número da versão** (ativa o modo desenvolvedor).
2. **Configurações › Sistema › Opções do desenvolvedor** › ative **Depuração USB**.
3. Conecte o cabo e aceite a pergunta "Permitir depuração USB?" no celular.
4. No computador:
   ```powershell
   & "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe" devices
   & "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe" install -r "Kino.app\bin\Release\net10.0-android\com.kino.gestao-Signed.apk"
   ```
   A saída `Success` indica que o app **Kino** já aparece na gaveta de aplicativos.

### 3) Instalar no celular — opção B: sem cabo (arquivo)
1. Envie o `.apk` para o celular (Google Drive, WhatsApp "mensagem para mim", e-mail ou cabo como pendrive).
2. Abra o arquivo pelo app **Arquivos/Downloads**.
3. O Android pedirá para **permitir instalar apps desta fonte** (Configurações › Apps › Acesso especial ›
   Instalar apps desconhecidos › ative para o app usado para abrir o arquivo).
4. Toque em **Instalar**. Se o Play Protect avisar "app não verificado", toque em **Mais detalhes › Instalar assim mesmo**
   (é esperado para apps fora da Play Store).

### 4) Primeiro acesso
Com a API rodando (perfil `lan`) e o celular na mesma rede: abra o Kino › **⚙ Configurar servidor** ›
`http://IP-DO-COMPUTADOR:5000` › **Testar conexão** › entre com uma das contas de demonstração.

---

## Testes automatizados
```powershell
dotnet test Kino.Tests
```
Cobrem: login e 401, RBAC (motorista recebe 403 em financeiro/frota/dashboard e não vê valor/cliente das viagens),
abrir/fechar viagem com validação de hodômetro e idempotência, despesa offline sem duplicar (`clientRef`), dashboard
(lucro = receitas − despesas; custo/km = despesas ÷ km), potes ≤ 100%, manutenção gerando saída e atualizando o
hodômetro, rollback do financiamento e validação de status × data de pagamento. Cada execução usa um banco temporário.

---

## API — endpoints
Todas as rotas (exceto `/health` e `/auth/login`) exigem `Authorization: Bearer <token>`.
Valores em reais (`850.5`), datas `yyyy-MM-dd`, enums como texto. Erros de validação: `400 { erro, detalhes:[{campo,mensagem}] }`.

| Método | Rota | Descrição | Perfil |
|---|---|---|---|
| POST | `/auth/login` | Login → `{ token, usuario }` | público |
| GET | `/auth/me` | Usuário logado | todos |
| GET/POST/PUT/DELETE | `/categorias`, `/formas-pagamento` | Cadastros base | Admin |
| GET/POST | `/transactions` | Lista (filtros `tipo,status,categoriaId,de,ate,dividaId`) / cria (`clientRef`, `veiculoId` opcionais) | Admin |
| GET/PATCH/DELETE | `/transactions/{id}` | Detalhe / edita / exclui | Admin |
| POST | `/transactions/{id}/pagar` | Baixa (exige `dataPagamento`) | Admin |
| POST/GET | `/transactions/{id}/comprovante` | Upload (JPEG/PNG/WEBP até 5 MB) / download | Admin |
| GET/POST | `/debts`, `/debts/{id}` | Dívida + N parcelas (transacional) | Admin |
| GET | `/balance`, `/balance/projecao` | Saldo atual / projeção mensal | Admin |
| GET | `/trips`, `/trips/{id}` | Viagens (motorista: só as suas, sem dados financeiros) | todos |
| POST | `/trips` | Cria viagem (`veiculoId`, `motoristaId`, `valor` → frete a receber) | Admin |
| POST | `/trips/{id}/iniciar` | `{ km }` abre a viagem (km ≥ hodômetro do veículo) | dono/Admin |
| POST | `/trips/{id}/encerrar` | `{ km }` fecha (km ≥ inicial) e atualiza o hodômetro | dono/Admin |
| GET/POST | `/trips/{id}/despesas` | Despesas da viagem (`clientRef` p/ offline) | dono/Admin |
| GET | `/trips/opcoes-despesa` | Categorias de saída e formas de pagamento | todos |
| PATCH | `/trips/{id}/status` | Altera status | dono/Admin |
| POST | `/trips/{id}/pagamento` | Registra recebimento do frete | Admin |
| GET/POST/PUT/DELETE | `/veiculos`, `/veiculos/{id}` | Frota (DELETE desativa se houver histórico) | Admin |
| GET/POST | `/veiculos/{id}/manutencoes` | Manutenções (gera saída "Manutenção") | Admin |
| GET | `/usuarios/motoristas` | Motoristas para atribuir viagens | Admin |
| GET | `/dashboard?de=&ate=&meses=` | Indicadores de BI | Admin |
| GET/PUT | `/potes` | Potes do lucro (soma ≤ 100%) | Admin |

---

## Regras de negócio
- **Dinheiro:** > 0, no máx. 2 casas, guardado em centavos (inteiro). `Pago` exige `dataPagamento`; `Pendente` não pode
  tê-la (também `CHECK` no banco). Categoria deve combinar com o tipo (entrada/saída) e estar ativa.
- **Saldo atual** = Σ entradas pagas − Σ saídas pagas. **Projeção:** saldo + pendências mês a mês (vencidas entram no mês atual).
- **Financiamento:** N saídas pendentes mensais, tudo em uma transação (rollback). Demonstração do rollback:
  `Dev:AllowFailureSimulation=true` + `"simularFalhaNaParcela": 3` no `POST /debts`.
- **Viagem:** frete gera entrada pendente (vencimento = previsão de chegada). Abrir exige km ≥ hodômetro do veículo;
  fechar exige km final ≥ inicial (e distância ≤ 10.000 km, contra erro de digitação); fechar atualiza o hodômetro.
- **Manutenção:** gera saída "Manutenção" vinculada ao veículo (mesma transação) e atualiza o hodômetro. Próxima revisão
  = km da última preventiva + intervalo; alerta "em breve" a 2.000 km.
- **Dashboard (regime de caixa):** receitas/despesas pagas no período; km = viagens concluídas no período;
  custo/km = despesas ÷ km; lucro/km = lucro ÷ km. Potes dividem o lucro positivo pelos percentuais configurados.

---

## Publicação em nuvem (opcional)
A entrega foi prototipada com a API **local** (custo R$ 0,00). Para hospedar:
1. `docker build -t kino-api ./Kino.Api` (o `Dockerfile` expõe a porta 8080 e grava o banco em `/data`).
2. No provedor de containers, defina a variável `Jwt__Secret` e **monte um volume persistente em `/data`** — em planos
   gratuitos com disco efêmero o SQLite é apagado a cada reinício; nesse caso migre para PostgreSQL gerenciado.
3. Use HTTPS na URL pública e informe-a no app em **⚙ Configurar servidor**.
> Confira limites e preços atuais de cada provedor antes de citar custos.

---

## Solução de problemas
| Sintoma | Causa provável / solução |
|---|---|
| `Jwt:Secret não configurado` ao subir a API | Rode o `dotnet user-secrets set "Jwt:Secret" ...` (32+ caracteres). |
| Erro `SQLite ... no such table/column` | Banco de versão antiga: apague `Kino.Api/data/` e rode de novo. |
| `XA0030 ... JDK 25` no build Android | Instale o **JDK 21** e passe `-p:JavaSdkDirectory=...`. |
| `XA5300 ... SDK do Android` | Passe `-p:AndroidSdkDirectory="$env:LOCALAPPDATA\Android\Sdk"`. |
| Caminho longo (> 260) no Windows | Clone o repositório em uma pasta curta (ex.: `C:\src\kino`). |
| App: "Sem conexão com o servidor" | API parada, IP errado ou firewall. Use **Testar conexão**; libere a porta 5000. |
| Celular não aparece no `adb devices` | Ative a depuração USB, troque o cabo/porta, aceite o aviso no celular. |
| "Acesso negado para o seu perfil" | Função exclusiva do Admin (o motorista não acessa financeiro/frota). |

## Segurança
Nunca versionar `data/`, `uploads/`, `.env`, `.keystore` nem segredos (`Jwt:Secret` fica em user-secrets/variável de
ambiente). Senhas com BCrypt; mesma mensagem para e-mail inexistente e senha errada; nomes de arquivos de comprovante
aleatórios e tipo detectado pelos bytes. Limitações conhecidas: sem limite de tentativas de login, sem refresh token,
sem cadastro de usuários pela interface (criados pelo seed).
