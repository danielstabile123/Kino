# Roteiro — Vídeo "Tutorial do Usuário" do Kino (≈ 4 min 30 s)

**Público:** gestor logístico e motorista. **Formato:** gravação da tela do celular (Android: "Gravador de tela" no menu
rápido; ou espelhamento no PC com `scrcpy --record kino.mp4`) + narração. Publicar no YouTube (não listado), Drive ou Loom.

**Antes de gravar**
- API rodando com dados de demonstração **novos** (apague `Kino.Api/data/` e rode `dotnet run --launch-profile lan`).
- App instalado e servidor configurado; modo "Não perturbe" ligado; brilho alto; fonte padrão.
- Ensaiar uma vez: os números de km a digitar estão abaixo.

| Tempo | Tela / ação | Narração (sugestão) |
|---|---|---|
| 0:00–0:20 | Ícone do Kino → tela de login | "Este é o Kino, o app que reúne o caixa e a operação da sua transportadora. Vamos ver o dia a dia do motorista e do gestor." |
| 0:20–0:45 | Login como **motorista** (`motorista@kino.com` / `motorista123`). Mostrar abas Início, Viagens, Perfil | "O motorista entra com e-mail e senha. Ele só vê as suas viagens — valores de frete e o financeiro ficam restritos ao gestor." |
| 0:45–1:25 | **Abrir viagem:** Início › Próximas viagens › *Uberlândia → Campinas* › **▶ Iniciar viagem** › digitar o hodômetro do Scania (o valor mostrado em Frota, ex.: `85004`) › Confirmar | "Antes de sair, ele abre a viagem e informa o km do hodômetro. O app não aceita um km menor que o último registrado do caminhão." |
| 1:25–1:55 | **Despesa:** na mesma viagem › **+ Lançar despesa** › Combustível › `850,00` › Cartão de débito › Salvar | "Abasteceu? Lança a despesa na hora: categoria, valor e forma de pagamento." |
| 1:55–2:25 | **Offline:** ligar o modo avião › lançar Pedágio `42,60` → "Salvo no aparelho" › mostrar faixa amarela e "⏳" › desligar modo avião › puxar para atualizar › Perfil mostra 0 pendentes | "Sem sinal na estrada? Sem problema: o Kino guarda no aparelho e envia sozinho quando a internet volta, sem duplicar nada." |
| 2:25–2:55 | **Fechar viagem:** viagem em andamento *Belo Horizonte → São Paulo* › **■ Encerrar viagem** › km final = km inicial + `592` › Encerrar | "Chegando ao destino, ele encerra informando o km final. O app calcula os quilômetros rodados e atualiza o hodômetro do caminhão." |
| 2:55–3:10 | Perfil › Sair › login como **gestor** (`admin@kino.com` / `admin123`) | "Agora a visão do gestor." |
| 3:10–3:30 | **Cadastrar despesa (gestor):** Financeiro › **+ Lançamento** › Saída › "Seguro do caminhão" › `1.200,00` › Outras despesas › veículo RMS34A0 › Salvar. Mostrar a lista e a baixa de um pendente | "No financeiro, o gestor registra despesas e receitas e dá baixa nas contas com um toque." |
| 3:30–4:20 | **Painel:** lucro do período, margem, km rodados, **custo por km**, receita por km, lucro por km; tocar em um mês do gráfico; rolar até categorias, potes e veículos; trocar para "Últimos 6 meses" | "No painel, o lucro do período e, principalmente, o custo por quilômetro: aqui, cada km custa R$ X e o frete paga R$ Y, então sobra R$ Z por km. No gráfico, verde são receitas, vermelho despesas e a linha azul o lucro — toque no mês para ver os valores. Abaixo: para onde vai o dinheiro, a divisão do lucro em potes e qual caminhão rende mais." |
| 4:20–4:35 | Frota (selos de revisão) e encerramento | "Na frota, o Kino avisa quando a revisão está chegando. Kino: seu caixa e sua frota no mesmo lugar." |

**Checklist da entrega do vídeo:** duração entre 3 e 5 minutos · link com acesso "qualquer pessoa com o link" · link
colado no README, no relatório (✎) e no envio da atividade.
