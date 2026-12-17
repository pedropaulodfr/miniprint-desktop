# Etiquetas adesivas (modo adesivo)

Documentação do modo de impressão em **papel térmico adesivo** do MiniPrint
Desktop. Explica o que foi implementado, como o papel é configurado, como o
desenho é montado e impresso e — principalmente — **o que a SC03h-5718 realmente
suporta**.

> Resumo da limitação física: **não há sensor de gap, marca preta nem calibração
> automática identificados no protocolo**. O alinhamento inicial do rolo é manual
> e o avanço usa o comando `0xA1`, já confirmado no equipamento. Nenhum comando
> novo foi inventado.

---

## 1. Onde fica

| Item | Caminho |
|---|---|
| Aba da interface | **Etiquetas** (`LabelsView`) |
| Formatos de papel | `src/MiniPrint.Core/Labels/LabelPaperFormat.cs` |
| Conversão mm ↔ pontos | `src/MiniPrint.Core/Labels/LabelUnits.cs` |
| Geometria da tira | `src/MiniPrint.Core/Labels/LabelGeometry.cs` |
| Composição da tira | `src/MiniPrint.Core/Labels/LabelSheetComposer.cs` |
| Lote e numeração | `src/MiniPrint.Core/Labels/LabelSettings.cs` (`LabelBatchPlanner`) |
| Validação/legibilidade | `src/MiniPrint.Core/Labels/LabelValidator.cs` |
| Exemplos de modelos | `src/MiniPrint.Core/Labels/LabelSamples.cs` |
| Renderização da etiqueta | `src/MiniPrint.Imaging/LabelRenderer.cs` |
| Códigos de barras e QR | `src/MiniPrint.Imaging/BarcodeRenderer.cs` |
| Telas e ViewModels | `src/MiniPrint.Desktop/ViewModels/LabelsViewModel.cs`, `LabelHomeViewModel.cs`, `LabelPrintViewModel.cs` |
| Editor | o **mesmo** `VisualEditorViewModel`/`VisualEditorView` da aba Modelos, em modo etiqueta |

Arquivos de dados (em `%LOCALAPPDATA%\MiniPrintDesktop`):

| Arquivo | Conteúdo |
|---|---|
| `label-formats.json` | formatos de papel adesivo |
| `labels.json` | modelos de etiqueta (desenho + campos) |
| `settings.json` | modo de papel, energia, velocidade, limiar, avanço final |

Os modelos de documento convencionais continuam em `templates.json`. **Nada do
modo convencional foi movido ou alterado.**

---

## 2. Dois modos de papel

O modo é escolhido na tela **Imprimir**, na tela **Etiquetas** e em
**Configurações → Modo de papel e etiquetas adesivas**. A escolha é persistida em
`settings.json` (`PaperMode`: `Convencional` ou `Adesivo`) e a janela abre na aba
correspondente.

- **Convencional**: texto, imagem e modelos de documento (fluxo anterior,
  inalterado).
- **Adesivo**: formatos de papel, modelos de etiqueta, lote, pré-visualização e
  impressão pela mesma conexão Bluetooth.

---

## 3. Conversão de unidades

A SC03h imprime **384 pontos por linha** (48 mm). A escala usada é:

```
1 ponto = 0,125 mm       8 pontos = 1 mm
384 pontos = 48 mm       320 pontos = 40 mm
240 pontos = 30 mm       160 pontos = 20 mm
```

Todas as dimensões são configuradas em milímetros, com passo de 0,5 mm
(4 pontos), e convertidas para pontos com arredondamento. A interface sempre
mostra as duas unidades.

A largura máxima é validada contra a largura real do cabeçote (384 pontos). Um
formato de **50 mm de largura não cabe** nesse cabeçote: ele existe na lista de
predefinições (conforme pedido), mas é marcado como inválido e a impressão é
bloqueada até o usuário reduzir a largura ou usar a orientação paisagem.

---

## 4. Configuração do formato de papel

Cada formato (`LabelPaperFormat`) guarda:

| Campo | Significado |
|---|---|
| Nome | identificação do formato (ex.: "Etiqueta de produtos") |
| Tipo | **contínuo** (sem etiquetas separadas) ou **pré-cortado** |
| Orientação | retrato ou paisagem (troca largura e altura) |
| Largura / Altura | dimensões físicas da etiqueta, em mm |
| Margem superior/inferior/esquerda/direita | área de segurança interna |
| Espaçamento horizontal / vertical | distância entre etiquetas, em mm |
| Quantidade de etiquetas por linha | 1 a 4 (usa o espaço lateral do cabeçote) |
| Início do rolo | distância do começo do papel até a primeira etiqueta |
| Deslocamento X | deslocamento horizontal da etiqueta no cabeçote |

### 4.1 Predefinições

`20 × 30`, `30 × 20`, `30 × 40`, `40 × 30`, `40 × 50`, `50 × 30` e `50 × 50` mm.
São apenas pontos de partida: podem ser editadas, duplicadas e excluídas. Os
tamanhos de 50 mm são mantidos para uso em cabeçotes maiores e aparecem com
aviso de incompatibilidade no cabeçote atual.

As alterações são salvas automaticamente em `label-formats.json` (gravação
atômica, mesmo padrão do histórico e das configurações).

### 4.2 Validações aplicadas

- largura e altura dentro dos limites e da largura do cabeçote;
- margens que consumam toda a etiqueta;
- linha de etiquetas (colunas × largura + espaçamentos + deslocamento) que
  passe do cabeçote;
- área útil mínima de 2 mm em cada sentido (aviso).

Um formato inválido não impede abrir o aplicativo nem editar o desenho, mas
**bloqueia a impressão** com a explicação na tela.

### 4.3 Comportamento contínuo × pré-cortado

O tipo influencia as orientações mostradas na interface e os valores padrão de
espaçamento. **Não existe detecção automática**: em ambos os casos o programa usa
o espaçamento configurado e o início do rolo em branco.

---

## 5. Modelos de etiquetas

Um modelo de etiqueta é um `DocumentTemplate` com layout absoluto de tamanho
fixo (`AutoHeight = false`) e `LabelFormatId` apontando para o formato usado no
desenho. As dimensões também ficam gravadas no próprio layout, então excluir o
formato não quebra o modelo.

A área **Modelos de etiquetas** permite criar, editar, duplicar, excluir,
exportar, importar e adicionar exemplos prontos (produto, preço, identificação,
endereço e validade). Os exemplos são construídos no tamanho do formato ativo.

### 5.1 Campos dinâmicos

O sistema de campos da aba Modelos é reutilizado integralmente: texto curto,
texto longo, número, valor monetário, data, **hora**, CPF, CNPJ, telefone, lista
de opções, máscaras, validação e campos obrigatórios. No texto, use `{{chave}}`;
nos códigos, o conteúdo também aceita `{{chave}}`.

---

## 6. Editor de etiquetas

O editor é o **mesmo** da aba Modelos, em modo etiqueta:

- arrastar, redimensionar, alinhar, distribuir, agrupar, camadas, copiar/colar,
  duplicar, undo/redo, guias e encaixe;
- réguas, grade e limite da área imprimível;
- **área física fixa** (não há altura automática);
- elementos fora da etiqueta ficam com **borda vermelha** e o rótulo
  "Fora da área";
- painel de validação lista elementos fora da área, textos com fonte abaixo de
  6 pt, traços finos e problemas de código;
- códigos de barras e QR Code na paleta (**Códigos**), com propriedades de
  conteúdo, simbologia, texto sob as barras, margem e correção de erro;
- salvar bloqueia com confirmação quando há problemas; a impressão é bloqueada
  até corrigir.

O zoom inicial já mostra a etiqueta inteira, porque etiquetas pequenas ficariam
ilegíveis em 100%.

### 6.1 Códigos implementados

| Simbologia | Conteúdo aceito | Validação |
|---|---|---|
| Code 128 | ASCII imprimível | codificação + leitura de volta nos testes |
| Code 39 | ASCII imprimível | idem |
| EAN-13 | 12 dígitos (verificador calculado) ou 13 com verificador | dígito verificador conferido |
| EAN-8 | 7 ou 8 dígitos | dígito verificador conferido |
| QR Code | texto/URL, níveis L, M, Q e H | codificação + leitura de volta nos testes |

A codificação usa **ZXing.Net 0.16.11** (Apache-2.0), somente para **escrita** —
nenhuma câmera ou leitura em tempo real é usada no aplicativo. O desenho das
barras é vetorial, monocromático e entra no raster de 1 bit; não há meio-tom em
código de barras. O conteúdo com campo dinâmico só é validado depois de
preenchido.

---

## 7. Impressão: individual e em lote

A tela **Preencher e imprimir** oferece:

- **Todas iguais**: quantidade de etiquetas e cópias de cada uma;
- **Conteúdos diferentes**: uma linha por etiqueta (adicionar, duplicar, remover,
  limpar), cada uma com seus valores e cópias;
- **Numeração sequencial**: escolhe um campo, primeiro número, incremento,
  dígitos com zeros à esquerda, prefixo e sufixo; pode gerar uma linha por
  etiqueta;
- **Pré-visualização** da etiqueta com ampliação de 1× a 8×, margem de segurança
  tracejada e exportação em PNG;
- **Prévia da tira** montada para o lote, com exportação em PNG;
- **Qualidade e alimentação** (área avançada): energia, velocidade, limiar,
  brilho, contraste, inversão, avanço final e comandos de avanço manual;
- andamento por etiqueta ("Etiqueta 3 de 30") e **cancelamento** durante o envio.

Limites de segurança: até **250 etiquetas por trabalho** e até **24.000 linhas**
por tira; acima disso a interface orienta dividir em lotes.

### 7.1 Como a tira é montada

1. Para cada etiqueta, o desenho é renderizado exatamente no tamanho do formato
   (`LabelRenderer` → `VisualTemplateRenderer`, mesmo raster de 1 bit).
2. As etiquetas são posicionadas lado a lado e em linhas, com os espaçamentos
   configurados, sobre uma tira de largura igual ao cabeçote
   (`LabelSheetComposer`).
3. Um único trabalho é enviado pelo pipeline existente
   (`PrinterService` → `CatPrinterClient` → `CatPrinterSequence` → BLE), com
   energia/velocidade próprias de etiqueta, quando configuradas.

Não existe um segundo caminho de Bluetooth.

### 7.2 Avanço final

Por padrão, o avanço do fim do trabalho é a configuração global
(`FeedLines + margem de segurança`). Em **Avanço final** é possível definir um
valor próprio em milímetros para o modo adesivo; `0` mantém o global. O valor
vai no comando `0xA1`.

> Um lote grande ocupa o rolo inteiro? Não: o avanço final acontece **uma vez**,
> depois da última etiqueta. Entre etiquetas existe apenas o espaçamento
> configurado, que já faz parte das linhas impressas (em branco).

---

## 8. Pré-visualização e renderização

A pré-visualização e a impressão usam o **mesmo renderizador**:

```
DocumentTemplate + valores ──► VisualTemplateRenderer (GDI+, 24 bpp)
                                   │  luminância
                                   │  brilho/contraste
                                   │  limiar → 1 bit
                                   │  inversão (opcional)
                                   ▼
                              MonochromeBitmap
                                   │
                 ┌─────────────────┴─────────────────┐
                 ▼                                   ▼
        PreviewRenderer (WPF/PNG)          LabelSheetComposer → impressão
```

O resultado é sempre monocromático, com o mesmo limiar e a mesma binarização que
vão para o papel. A exportação em PNG grava o bitmap de 1 bit já pronto para
impressão (não é uma maquete colorida).

---

## 9. Alimentação do papel e limitações do hardware

O que foi **verificado** no protocolo e no equipamento:

- `0xA1` avança o papel (2 bytes little-endian, em pontos) — **confirmado no
  uso físico**;
- `0xA0` (retrair) existe nas referências, mas **não foi testado** no aparelho;
  o aplicativo não o oferece;
- o cabeçote fica alguns milímetros antes do lacre; por isso o avanço final de
  segurança existe;
- a resposta de estado `0xA3` informa papel, tampa, cabeçote quente, bateria
  fraca e ocupada. Ela **não informa posição no rolo**.

O que **não existe** no protocolo conhecido desta unidade:

- sensor de gap / espaçamento entre etiquetas pré-cortadas;
- sensor de marca preta;
- calibração automática de etiqueta;
- leitura de posição do rolo.

Por isso o modo adesivo oferece apenas:

- **Avançar uma etiqueta** (altura + espaçamento vertical do formato);
- **Posicionar início do rolo** (usa o início configurado);
- **Avançar X mm**;
- ajuste do início e do deslocamento no formato.

Esses botões enviam o comando `0xA1` real. O alinhamento do rolo é manual: gire
o rolo ou use o avanço até a primeira etiqueta ficar na posição.

---

## 10. Qualidade de impressão

Controles e efeito real:

| Controle | Onde vai | Efeito |
|---|---|---|
| Intensidade (energia) | `0xAF` | mais escuro / mais claro |
| Velocidade | `0xBD` | menor = mais rápido; afeta o aquecimento |
| Limiar | binarização | ponto de corte preto/branco |
| Brilho | luminância | clareia/escurece tons |
| Contraste | luminância | separa tons claros e escuros |
| Inverter | raster final | troca preto por branco |
| Meio-tom das imagens | por elemento | Floyd-Steinberg, Atkinson, Bayer 4/8, limiar |
| Margem do código | desenho do símbolo | zona de silêncio |
| Espessura de linha/retângulo | desenho | traços finos podem falhar |
| Avanço final | `0xA1` | distância até o corte |

Não foram criados controles sem efeito no raster. Textos abaixo de 6 pt e
códigos com menos de 2 pontos por módulo geram **avisos de legibilidade**.

---

## 11. Testes

Automáticos (`tests/MiniPrint.Tests`):

| Arquivo | Cobre |
|---|---|
| `LabelTests.cs` | conversão mm↔pontos, predefinições, validação de formatos, colunas, orientação, persistência em JSON, composição da tira, posicionamento, lote, numeração, dígito verificador EAN, validação de limites/legibilidade, exemplos |
| `LabelRenderTests.cs` | codificação e **decodificação** de Code 128, Code 39, EAN-13, EAN-8 e QR; renderização no tamanho exato; inversão; código dinâmico `{{campo}}`; leitura do código a partir do raster final |
| `LabelPrintTests.cs` | impressão simulada do lote completo (linhas, energia, velocidade), comparação bit a bit do raster enviado, cancelamento, 30 etiquetas, espaços em branco entre etiquetas |
| `LabelHostTests.cs` | semeadura de formatos, criação a partir do formato, persistência em `labels.json`, exemplos, abertura da impressão, exclusão de formato |

Nenhum teste imprime papel. Os testes de impressão usam o simulador
(`SimulatedPrinterTransport`), que valida frames, CRC, controle de fluxo e
reconstrói o raster recebido.

A verificação da interface (`MiniPrint.exe --selftest`) percorre as **7 abas**,
abre o editor de etiqueta e a tela de impressão e grava
`%LOCALAPPDATA%\MiniPrintDesktop\selftest.txt` com os erros de binding.

Teste de interface completo com capturas: `_e2e\05-etiquetas.ps1`
(usa UI Automation e restaura os dados reais ao final).

```powershell
dotnet test tests\MiniPrint.Tests\MiniPrint.Tests.csproj
powershell -NoProfile -ExecutionPolicy Bypass -File _e2e\05-etiquetas.ps1
```

---

## 12. O que falta validar no papel

A impressão física não é executada automaticamente. Para validar a etiqueta no
equipamento:

1. carregue um rolo adesivo e alinhe a primeira etiqueta;
2. crie/usar um formato com as dimensões reais do rolo (meça largura, altura,
   espaçamento e início);
3. imprima **uma** etiqueta de teste (valores de exemplo, pelo editor) e ajuste
   energia e velocidade;
4. imprima um lote pequeno (3 a 5) e confira o espaçamento vertical;
5. ajuste o início do rolo / deslocamento X se o desenho estiver fora de centro;
6. só então imprima o lote grande.

Sugestões de medidas para o relatório: largura/altura reais da etiqueta, gap,
início do rolo, energia e velocidade usadas, e uma foto do resultado.

---

## 13. Compatibilidade e migração

- `AppSettings.SchemaVersion` passou de 1 para 2. Arquivos antigos continuam
  válidos: os campos novos (`PaperMode`, `Labels`) usam os padrões
  (convencional, energia 0x6000, velocidade 32, limiar 180).
- `DocumentTemplate` ganhou `LabelFormatId` (nulo nos modelos convencionais).
  Modelos antigos abrem normalmente.
- Formatos e modelos de etiqueta ficam em arquivos próprios: nenhum arquivo
  existente é reescrito.
- O modo convencional usa exatamente o mesmo pipeline e as mesmas configurações
  de antes.

---

## 14. Limitações conhecidas

- Sem sensor de gap/marca preta: posicionamento inicial e espaçamento são
  **manuais/estimados**.
- Larguras acima de 48 mm não cabem no cabeçote de 384 pontos.
- Em etiquetas muito pequenas, códigos de barras longos não cabem com 2 pontos
  por módulo; o app avisa e bloqueia quando não é possível imprimir.
- Um lote é enviado como **uma** tira; cancelar no meio deixa a etiqueta parcial
  no papel.
- Não há comando de retração de papel (`0xA0`) implementado.
- A validação física (etiqueta adesiva real) depende do rolo e do usuário; ver
  seção 12.
