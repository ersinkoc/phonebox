# Plano de implementação: Home Assistant Voice Command (Issue #1271)

## Escopo aprovado

Fase 1, **Tap to talk**:

- Nenhuma wake word.
- Nenhum streaming ou protocolo WebSocket/Wyoming nesta fase.
- Reuso integral do Dictation Android para Speech-to-Text, idioma e reconhecimento on-device.
- Texto reconhecido enviado ao Agent.
- Agent envia o texto ao endpoint oficial `/api/conversation/process` do Home Assistant.
- Token do Home Assistant permanece exclusivamente no Agent.
- Resposta exibida no card e, opcionalmente, sintetizada com TTS nativo do Android.
- Widget desativado por padrão na criação do usuário.
- Texto falado e resposta nunca registrados.

## Arquivos centrais

- `agent/PhoneBox.Agent/HomeAssistant.cs`
- `agent/PhoneBox.Agent/Program.cs`
- `agent/PhoneBox.Agent/Lan.cs`
- `agent/PhoneBox.Agent/widgets.json`
- `agent/PhoneBox.Agent/PanelWidgets.cs`
- `android/app/src/main/java/net/oxog/phonebox/deskpanel/Dictation.kt`
- `android/app/src/main/java/net/oxog/phonebox/deskpanel/MainActivity.kt`
- `android/app/src/main/assets/www/widgets/dictate.js`
- `android/app/src/main/assets/www/i18n.js`
- `PRIVACY.md`
- `agent/PhoneBox.Agent.Tests/HomeAssistantConversationTests.cs`
- `tools/ui-tests/ha-voice.spec.js`

## Arquitetura

```text
Botão do widget
  -> Dictation.kt / SpeechRecognizer
  -> window.onAndroidSpeech
  -> POST /api/conversation/process no Agent
  -> Bearer token do Home Assistant no Agent
  -> POST /api/conversation/process no Home Assistant
  -> resposta JSON limitada
  -> card do widget
  -> Android TextToSpeech (opcional)
```

## Etapa 1: núcleo Agent

- [x] Criar uma operação de conversa em `HomeAssistant.cs`.
- [x] Ler URL e token da configuração atual.
- [x] Validar o URL, o widget e o tamanho do texto.
- [x] Rejeitar fala não vinculada a um ID de comando configurado; enviar somente o ID correspondente no campo `text` e, quando informado, `language` ao `/api/conversation/process` (uma fala diferente não gera uma requisição ao Home Assistant).
- [x] Extrair somente a resposta de fala do JSON oficial.
- [x] Limitar a resposta recebida e a resposta enviada ao telefone.
- [x] Devolver erros HTTP estáveis sem incluir URL, token, texto ou resposta.
- [x] Não criar log com texto reconhecido ou resposta.

## Etapa 2: endpoint protegido

- [x] Adicionar `POST /api/conversation/process` ao `Program.cs`.
- [x] Resolver o widget por `X-PhoneBox-Device` e `widget=page/widget`.
- [x] Confirmar que o widget está habilitado e é um widget HA Voice.
- [x] Adicionar `/api/conversation/process` ao allow-list Wi-Fi porque o aplicativo emparelhado usa a mesma rota pelo transporte USB ou Wi-Fi.
- [x] Confirmar que o phone key é exigido no canal LAN, enquanto chave de webhook, origem não vazia e chamadas sem chave continuam bloqueadas.

## Etapa 3: testes Agent com fake HA

- [x] Criar uma classe fake HA baseada em `HttpListener`.
- [x] Validar `Authorization: Bearer ...` e o método/path corretos.
- [x] Testar sucesso, texto vazio, texto longo, widget ausente e widget oculto.
- [x] Testar Home Assistant não configurado, 401 e 500.
- [x] Testar que o token não aparece na resposta JSON ou em logs.
- [x] Testar timeout e transições de configuração sem reutilizar servidor/token antigo.
- [x] Cobrir `Lan.AllowedOverLan` garantindo que `/api/conversation/process` fique permitido no canal Wi-Fi para o aplicativo emparelhado.

## Etapa 4: widget Android

- [x] Registrar `ha-voice` em `widgets.json` com opção `tts=false`.
- [x] Criar o módulo frontend do widget.
- [x] Reutilizar o mesmo bridge `bridge.listen`, mapa de sessões e callbacks do Dictation.
- [x] Reutilizar `language` e `offline` sem duplicar reconhecimento nativo.
- [x] Cancelar a sessão ao sair da tela, trocar página ou fechar o app.
- [x] Exibir parcial, estado de envio e resposta final.
- [x] Não mostrar ou registrar o texto em logs.

## Etapa 5: TTS nativo

- [x] Adicionar `TextToSpeech` ao código Android protegido pelo bridge existente.
- [x] Manter TTS desativado por padrão.
- [x] Usar o idioma configurado no widget quando disponível.
- [x] Falar somente após resultado bem-sucedido.
- [x] Cancelar ao sair da tela, trocar página ou destruir o activity.
- [x] Cobrir inicialização ausente/erro como estado não fatal.

## Etapa 6: privacidade e traduções

- [x] Adicionar uma linha ao bloqueio de terceiros em `PRIVACY.md`.
- [x] Mencionar que todo o texto reconhecido chega ao Agent, onde é comparado com os IDs configurados; texto não associado não chega ao Home Assistant. Ao haver correspondência, o Agent envia apenas o ID ao HA do usuário e a resposta volta ao aparelho.
- [x] Reafirmar que áudio, texto e resposta não são registrados ou armazenados pelo PhoneBox.
- [x] Acrescentar somente novas entradas cirúrgicas em `i18n.js`.
- [x] Não reformatar nem reorganizar entradas existentes.
- [x] Completar traduções específicas do novo catálogo/opções nos 24 idiomas suportados.

## Etapa 7: testes de interface

- [x] Adicionar um spec Playwright para o novo widget.
- [x] Mockar `window.Android.canListen/listen/cancelListening`.
- [x] Simular ready, partial, final e erro.
- [x] Verificar a query/endpoint e o estado do card na execução automatizada.
- [x] Testar TTS ligado/desligado pelo bridge mockado.
- [x] Executar cancelamento ao sair da página e sessão de outro widget.

## Etapa 8: validação final

- [x] `python tools/check-release.py` — passou (152 widgets, 31 templates, 24 variantes)
- [ ] `dotnet test agent/PhoneBox.Agent.Tests` — suíte fake HA passou isoladamente; suíte completa encerrada por timeout após identificar uma falha ambiental em `ClaudeHookWslTests` (criação de link simbólico sem privilégio)
- [x] Node/npx desbloqueados no PATH da sessão; Chromium Playwright instalado.
- [ ] `cd tools/ui-tests && npm ci && npx playwright test` — os 5 testes HA Voice passaram; suíte completa encerrada por timeout nesta máquina.
- [ ] Build/lint Android: `cd android && .\gradlew.bat lintDebug assembleDebug` — JDK/JAVA_HOME encontrados; bloqueado pela ausência de Android SDK/`ANDROID_HOME` nesta máquina.
- [x] Revisar diff para confirmar ausência de wake word, streaming, WebSocket/Wyoming e vazamento de token no fluxo novo.
- [x] Revisar logs por conteúdo falado ou resposta: `ProcessVoiceAsync` não registra texto nem resposta.
- [ ] Preparar o PR com `Closes #1271` — pendente até concluir Android SDK/build e obter resumos finais das suítes completas.

## Regras não negociáveis

- Token HA nunca trafega ao telefone.
- Conteúdo falado ou respondido nunca é registrado.
- Reuso obrigatório do reconhecimento existente.
- Sem streaming, wake word ou protocolo de áudio contínuo nesta fase.
- Widget e TTS desativados por padrão.
- Texto máximo validado no Agent e no frontend.
- Nenhuma reformatação ampla em `i18n.js`.
