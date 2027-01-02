# Conectează un disc

**Conectează** pune discul în Linuxul și folderul salvate pentru el. Un disc fără ele întreabă o dată.

Deschide meniul unui disc și alege **Linux, folder și repornire…** ca să le schimbi.

- **Salvează** păstrează alegerea și nu conectează nimic.
- **Salvează și conectează** le face pe amândouă.
- **Folosește o singură dată** îl conectează deocamdată în alt loc. Ce este salvat rămâne.

Discurile conectate au două simboluri pe rândul lor: unul deschide folderul în Windows, celălalt deschide un terminal acolo. Într-o fereastră îngustă, ambele sunt în meniul discului.

## Mai multe discuri deodată

Bifează discurile și alege **Conectează**. Sunt conectate unul după altul și fiecare spune cum a mers. Unul care nu reușește nu le oprește pe celelalte.

Discurile care țin împreună pot avea un grup. Alege **Grup…** în meniul unui disc. Lista le arată apoi sub numele grupului, iar **Grupuri** de deasupra listei le conectează sau le deconectează pe toate. Un grup nu schimbă nimic pe discuri.

## Când se deschide aplicația

**Conectează-l când se deschide aplicația** se alege pentru fiecare disc, lângă **Conectează-l din nou după o repornire**. Prima opțiune aduce înapoi și un disc pe care l-ai deconectat tu. A doua funcționează fără aplicație, dar numai după o repornire a WSL sau a PC-ului. Cât timp totul este în pauză, niciuna nu conectează nimic.

## Dintr-o scurtătură sau un script

**Creează o scurtătură…** pune pe desktop o scurtătură care conectează un disc, mai multe discuri bifate sau un grup întreg. Același panou are comanda pentru un script. Ea nu deschide nicio fereastră, scrie un rând pentru fiecare disc și se încheie cu un număr:

- **0**: toate discurile sunt conectate.
- **1**: cel puțin un disc nu este conectat.
- **2**: un nume nu se potrivește cu niciun disc sau se potrivește cu mai multe. Nimic nu a fost conectat.

## După o repornire

Un disc revine doar dacă spui tu. Meniul paginii are **După o repornire…**. Acolo vezi ce a revenit și ce așteaptă și le poți pune pe toate în pauză.

Când PC-ul e ocupat, Linux poate deschide un terminal cu câteva secunde înainte ca discurile să revină. Folderele lor sunt blocate până atunci, așa că nu se scrie nimic pe lângă ele.

## L-a conectat altceva

Poate că un script a conectat un disc înainte să ai aplicația. Meniul paginii are **Discuri în Linux…**, iar o listă goală îl arată și ea când există un astfel de disc. **Păstrează…** îl ia în lista ta. Rămâne conectat, chiar și cât îl folosesc programe.

## Nu se conectează

Panoul spune de ce și ce ajută.

- **Folderul este folosit.** Dă-i discului alt folder în Linux.
- **Contul tău nu poate folosi fișierul.** Permite o dată. Windows te întreabă.
- **Linuxul lui lipsește.** Discul așteaptă până alegi altul. Aplicația nu ia niciodată unul singură.
- **Linux nu răspunde.** Încearcă din nou. Dacă nu ajută, repornește WSL. Asta închide toate programele din Linux. Fiecare disc care era conectat revine.
