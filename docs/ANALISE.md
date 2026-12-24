# Análise dos três programas

Evidências do REA (Ghidra 12.1.4) em `docs/evidencias/`, que fica fora do repositório. "Observado" = visto no arquivo; "inferido" = conclusão.

## CPU-Z 3.0.1 (x64), proprietário: só análise, nenhum código copiado
Alvo: `cpuz.exe`, SHA-256 `a0136904…905fbe`, 16.923 funções, 18.726 textos.

Fontes de dados observadas (textos, imports e nomes de classe):
| Dado | De onde vem |
|---|---|
| CPU, clocks, tensões | driver de kernel próprio, instalado como serviço (`CreateServiceW`) |
| SPD da memória | SMBus, com uma classe por chipset (Intel ICH/Z170/Z600, AMD X300/X600…) |
| Placa-mãe e BIOS | tabelas DMI (`GetSystemFirmwareTable`) e WMI |
| Vídeo | NVML, NVAPI, ADL (AMD) e ControlLib (Intel) |
| Discos | `\\.\PhysicalDrive%d`, `\\.\Scsi%d:` |

Os campos de cada aba saíram dos diálogos embutidos no executável (CPU, Mainboard, Memory, SPD, Graphics, Bench). Não descompilei os algoritmos de cada chipset.

## Core Temp 1.20.1, proprietário: não aberto no REA
A cláusula 4 da licença proíbe descompilar e desmontar. Usei só `Readme.txt`, `Changes.txt` e `CoreTemp.ini`: temperatura por núcleo, mín/máx/média, TjMax, carga, clock, VID, consumo, log em CSV.

## CrystalDiskInfo 9.9.2 (x64), MIT
Alvo: `DiskInfo64.exe`, SHA-256 `3be01fbd…9ec3`. Comparado com o código público (o repositório está na 9.9.5, então pode haver diferenças).
Observado no binário: S.M.A.R.T. por ATA, NVMe, Intel RST/VROC, CSMI, AMD RAIDXpert2, pontes USB (JMicron, ASMedia, Realtek) e WMI; limites de alerta 05, C5, C6 e FF.

## O que entrou no Ravel-Cleanup
| Função | Situação |
|---|---|
| CPU: nome, família, stepping, instruções, caches, microcódigo, clocks, tensões, consumo | sim |
| Codinome do processador | sim, por tabela pequena; modelos fora dela ficam vazios |
| Temperatura por núcleo, TjMax, mín/máx/média, CSV | sim |
| Memória: módulos, slots, temporizações do SPD | sim, em ns (como gravado no SPD) |
| Perfis XMP/EXPO e temporização ativa no controlador (CL em uso, FSB:DRAM) | **não** |
| Placa-mãe, BIOS, PCI, USB, tensões, ventoinhas | sim; tensões e ventoinhas dependem do chip da placa |
| Vídeo | sim; litografia, ROPs/TMUs e TDP **não** |
| S.M.A.R.T., vida, horas, gravações, histórico | sim |
| Benchmark e teste de carga | sim, com pontuação própria |
| Validação online, e-mail, residente, bandeja, temas, AAM/APM, proteção de superaquecimento residente | cortados de propósito |
