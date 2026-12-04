from decimal import Decimal

from dose import ROOT, read


def yen(raw):
    return format(Decimal(raw)/100,"+,.2f")


def pct(value):
    return format(Decimal(value)*100,".1f")+"%"


def verdict(value,positive="整合",negative="整合せず"):
    return "判定不能" if value is None else positive if value else negative


record=read(ROOT/"RESULT.json")
rows=record["rows"]
labels=("0体 初回","0体 再実行","10体","100体","1000体")
metrics=("humanRegistered","androidRegistered","totalRegistered","privateWorkers","privateCapacity","privateVacancies")
table=["| 追加条件 | 実際の受け入れ | 人の職場登録 | Androidの職場登録 | 職場登録計 | 3業種の職場登録 | 3業種の定員 | 3業種の空き枠 | 市の残高増減 |",
       "| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |"]
for label,row in zip(labels,rows):
    cells=[label,f"{row['admitted']:,}",*[f"{row[key]:,}" for key in metrics],yen(row["cashChangeRaw"])]
    table.append("| "+" | ".join(cells)+" |")

opening_jobs=record["controlRange"]
hlabels=dict(totalRegistered="職場登録計",humanRegistered="人の職場登録",cashChangeRaw="市の残高増減")
outside="、".join(hlabels[k] for k in record["h1OutsideFor"]) or "なし"

report = """# Androidを10体・100体・1000体増やしたときの名古屋の経済

同じセーブと開始残高150万（ゲーム内通貨）で、追加0・10・100・1000体を同じ30日間運転した。すべての条件に元のAndroid42体がいる。0体は既存の対照と再実行の2回、ほかは各1回。最大需要と無限資金の固定を外し、同じゲームのビルドと終了フレームで財政・職場定員を取得した。住宅の受け入れ先は少ない台数の条件を多い条件が含むことを住宅・世帯IDで照合した。

集計対象は17.28 km四方の地図全域。名古屋市の行政面積の62.2%が地図内で、受け入れ先は公式の区境界を使って照合した。

## 実測

"""
report += "\n".join(table)
report += f"""

## 事前仮説の判定

1. 10体の差は対照の観測幅に収まる。**{verdict(record['h1WithinObservedControlRange'])}**。対照の範囲外に出た指標は{outside}。
2. 100体では働き手が増え、同程度以上の定員を保ったまま空き枠が減る。**{verdict(record['h2VacancyHypothesis'],"支持","支持されず")}**。
3. 1000体では、追加100体より1体あたりの職場登録率が下がる。**{verdict(record['h3LowerWorkRegistrationShareAt1000'],"整合","反証")}**。100体で{pct(record['h3Shares'][0])}、1000体で{pct(record['h3Shares'][1])}。分母は受け入れ台数、分子は終点の新規Androidの職場登録。

増員なし2回の人の職場登録は{opening_jobs['humanRegistered'][0]:,}〜{opening_jobs['humanRegistered'][1]:,}、残高増減は{yen(opening_jobs['cashChangeRaw'][0])}〜{yen(opening_jobs['cashChangeRaw'][1])}。2回の幅は今回の比較に使った目安。

"""
for n,row in zip((10,100,1000),rows[2:]):
    report += f"- {n}体条件は{len(row['wardAdmissions'])}区で{row['admitted']}体を受け入れ、終了時に新規Android{row['retained']}体が残った。職場登録{row['newWorkRegistered']}体、実際の職場到着を観測したのは{row['newWorkArrivals']}体。\n"
report += """
3業種は工業・商業・オフィス。市の残高にはAndroidについて別途の購入費・充電費を加えていない。職場登録者と居住者は両方動くため、人数差は個人の失職を示さない。30日の単発試行で、長期の運用結果は検証範囲外。

- [運転前に固定した仮説と判定基準](PROTOCOL.md)
- [照合済みの差と業種別内訳](RESULT.json)
- [増員なしの再実行](dose-0000.json)、[10体](dose-0010.json)、[100体](dose-0100.json)、[1000体](dose-1000.json)
"""
with (ROOT/"REPORT.md").open("x",encoding="utf-8") as output:
    output.write(report)