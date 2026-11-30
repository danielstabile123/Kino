# Capturas de tela do manual

Salve aqui as capturas do app (PNG, retrato) com estes nomes. Depois rode `docs\gerar-pdfs.ps1` para gerar o PDF de novo:
cada imagem passa a ocupar a moldura de celular correspondente no manual.

| Arquivo | Tela (perfil) |
|---|---|
| `01-login.png` | Tela de login |
| `02-motorista-inicio.png` | Aba Início (motorista) |
| `03-viagem-iniciar.png` | Detalhe de viagem agendada com o botão "Iniciar viagem" (ou o diálogo do km) |
| `04-viagem-encerrar.png` | Diálogo "Encerrar viagem" com o km final |
| `05-despesa.png` | Formulário "Lançar despesa" |
| `06-frota.png` | Aba Frota (gestor) |
| `07-veiculo.png` | Detalhe do veículo com manutenções |
| `08-nova-viagem.png` | Formulário "Nova viagem" (gestor) |
| `09-financeiro.png` | Aba Financeiro |
| `10-lancamento.png` | Formulário "Novo lançamento" |
| `11-painel.png` | Painel — topo com lucro e KPIs |
| `12-graficos.png` | Painel — gráfico mensal / potes |
| `13-perfil.png` | Aba Perfil (sincronização) |
| `14-offline.png` | Qualquer tela com a faixa amarela de modo offline (ligue o modo avião) |

**Como capturar:** no celular, botões *Liga/Desliga + Volume −*. Ou, com o celular no USB:
```powershell
& "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe" exec-out screencap -p > docs\img\01-login.png
```
(no PowerShell 5, prefira `adb shell screencap -p /sdcard/t.png; adb pull /sdcard/t.png docs\img\01-login.png`).
