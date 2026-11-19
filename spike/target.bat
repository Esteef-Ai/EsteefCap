@echo off
rem Stand-in "game": moving test pattern, white flash + 1 kHz beep for 0.1 s every second.
ffplay -hide_banner -loglevel error -window_title EsteefCapTarget -x 1280 -y 720 -f lavfi "testsrc2=s=1280x720:r=60,drawbox=x=0:y=0:w=320:h=320:color=white:t=fill:enable='lt(mod(t\,1)\,0.1)'[out0];sine=f=1000:r=48000,volume='if(lt(mod(t\,1)\,0.1)\,0.8\,0)':eval=frame,aformat=channel_layouts=stereo[out1]"
