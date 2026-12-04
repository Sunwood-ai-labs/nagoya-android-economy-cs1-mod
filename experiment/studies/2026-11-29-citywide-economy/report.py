from decimal import Decimal

from economy import ROOT, read


summary = read(ROOT/"compare.json")
c, a, diff = (summary[key] for key in ("noExpansion","expansion","expansionMinusNoExpansion"))
wards = summary["admittedByWard"]
plan = read(ROOT/"admission-wards.json")
uncovered = [n for n,value in plan["wardAreaFractionInMap"].items() if value==0]
included = [name for name,value in wards.items() if value>0]


def amt(raw, sign=False):
    return format(Decimal(raw)/100,"+,.2f" if sign else ",.2f")


rows = [("市の残高増減","cashChangeRaw",True),("終了残高","endingCashRaw",True),
        ("終点の税・交通収入指標","closingTaxAndTransitIncomeRaw",True),
        ("終点の運営費指標","closingOperatingExpensesRaw",True),
        ("人の居住","humanResidents",False),("人の職場登録","humanWorkplaceRegistrations",False),
        ("Androidの居住","androidResidents",False),("Androidの職場登録","androidWorkplaceRegistrations",False),
        ("工業の定員","industrialCapacity",False),("工業の職場登録","industrialWorkers",False),
        ("工業の空き枠","industrialVacancies",False),("商業の定員","commercialCapacity",False),
        ("商業の職場登録","commercialWorkers",False),("商業の空き枠","commercialVacancies",False),
        ("オフィスの空き枠","officeVacancies",False),("Androidの店舗配送完了","androidCompletedDeliveries",False)]
table = ["| 30日後の指標 | 増員なし | 増員あり | 増員あり側の差 |",
         "| --- | ---: | ---: | ---: |"]
for label,key,money in rows:
    vals = [amt(item[key], index==2) if money else format(item[key],"+,d" if index==2 else ",d")
            for index,item in enumerate((c,a,diff))]
    table.append("| "+" | ".join([label,*vals])+" |")

details = f"""# 名古屋実寸マップでのAndroid増員と都市経済

同じセーブ、同じ開始残高1,500,000、同じ30日間で、既存Android42体のまま運営した場合と、{len(included)}区に{summary['admitted']}体を受け入れた場合を比較した。無限資金と最大需要の固定は解除し、開始残高はゲームの処理で一度だけそろえた。道路や市の予算設定、実寸マップの電力・上下水道の既存供給設定は両条件で共通。Androidの購入費・充電費は別計上していない。

## 対象範囲

集計は17.28 km四方のゲーム内マップ全域。2022年の国土数値情報の区境界を、ゲーム作成時と同じEPSG:6675と原点を使って重ねた。名古屋市の行政面積の{100*summary['wardAreaFractionOfOfficialCity']:.2f}%がマップ範囲内に入る。受け入れた各Androidの住宅IDを、予定した行政区の住宅座標と照合した。

受け入れた行政区は{'、'.join(included)}。マップとの面積の重なりがない区は{'、'.join(uncovered) or 'なし'}。

## 実測値

"""
details += "\n".join(table)
details += f"""

金額はゲーム内通貨。税・交通収入と運営費はシミュレーションの終点でゲームが返した指標で、30日間の累計は市の残高の増減で比較する。産業別の計数はマップ全域にある稼働中の建物を対象に、ゲーム内の職場定員と職場登録を読み取った。空き枠の数には通勤可能性や教育要件の検証を含めていない。

新規{summary['admitted']}体のうち終了時に{summary['newAndroidsRemaining']}体が残り、{summary['newAndroidsWithWorkRegistration']}体に職場登録、{summary['newAndroidsWithConfirmedWorkArrival']}体に到着の通知、{summary['newAndroidsWithCharging']}体に充電開始の記録があった。人の人口も変化しているため、職場登録の差から既存住民の失職は特定できない。各条件1回の試行。

両条件の開始フレーム{summary['startFrame']:,}、終了フレーム{summary['endFrame']:,}、開始時の財政・職場定員・職場登録を照合した。財政と職場定員はゲーム本体の終了フレームで取得し、人とAndroidの区分集計は直後の一時停止時に読み戻した。元セーブと保管コピーのハッシュは一致した。

- [差の検証結果](compare.json)
- [増員なしの実測](control.json)と[増員ありの実測](treatment.json)
- [行政区の座標と住宅IDの照合](admission-wards.json)
- [ゲーム内の実験処理](NagoyaEconomyTrial.cs)と[実行スクリプト](economy.py)
"""
with (ROOT/"REPORT.md").open("x",encoding="utf-8") as report:
    report.write(details)