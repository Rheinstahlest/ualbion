dx(){ DISPLAY=:77 xdotool "$@"; }
ds(){ DISPLAY=:77 import -window root /home/claude/$1.png 2>/dev/null || DISPLAY=:77 xwd -root -silent | convert xwd:- /home/claude/$1.png; }
mv(){ for i in 1 2 3 4 5 6 7 8 9 10 11 12; do dx mousemove_relative -- -40 -40; sleep .03; done; X=$1; Y=$2; while [ $X -gt 0 -o $Y -gt 0 ]; do a=$((X>4?4:X)); b=$((Y>4?4:Y)); dx mousemove_relative -- $a $b; sleep .02; X=$((X-a)); Y=$((Y-b)); done; sleep .15; }
cl(){ mv $1 $2; dx mousedown ${3:-1}; sleep .15; dx mouseup ${3:-1}; sleep .4; }
rel(){ X=$1; Y=$2; while [ $X -ne 0 -o $Y -ne 0 ]; do a=$X;b=$Y; [ $a -gt 3 ]&&a=3; [ $a -lt -3 ]&&a=-3; [ $b -gt 3 ]&&b=3; [ $b -lt -3 ]&&b=-3; dx mousemove_relative -- $a $b; sleep .03; X=$((X-a)); Y=$((Y-b)); done; sleep .3; }
