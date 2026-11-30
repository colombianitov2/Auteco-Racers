/* Offline game rules. Render-independent so collision/scoring can be verified. */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;else root.RacerCore=api;})(typeof globalThis==='object'?globalThis:this,function(){
  'use strict';
  const SCORE_LIMIT=9999,WIDTH=192,HEIGHT=692,PLAYER_WIDTH=57,PLAYER_HEIGHT=86,PLAYER_Y=HEIGHT-94-HEIGHT*.18,OBSTACLE_HEIGHT=19;
  const INITIAL_SPEED=110;
  const speedAt=t=>INITIAL_SPEED+1.5*t+.015*t*t;
  const distanceAt=t=>INITIAL_SPEED*t+.75*t*t+.005*t*t*t;
  const clamp=(x,a,b)=>Math.max(a,Math.min(b,x));
  function contactTime(a,b,adx,ady,bdx,bdy){
    let enter=0,leave=1;
    for(const [amin,amax,bmin,bmax,delta] of [[a.x,a.x+a.w,b.x,b.x+b.w,adx-bdx],[a.y,a.y+a.h,b.y,b.y+b.h,ady-bdy]]){
      if(Math.abs(delta)<1e-12){if(amax<bmin||amin>bmax)return Infinity;continue;}
      let one=(bmin-amax)/delta,two=(bmax-amin)/delta;if(one>two)[one,two]=[two,one];enter=Math.max(enter,one);leave=Math.min(leave,two);if(enter>leave)return Infinity;
    }
    return enter>=0&&enter<=1?enter:Infinity;
  }
  class Game{
    constructor({random=Math.random}={}){this.random=random;this.elapsed=0;this.x=WIDTH/3;this.speed=INITIAL_SPEED;this.maxSpeed=INITIAL_SPEED;this.distance=0;this.nextSpawn=230;this.nextId=1;this.obstacles=[];this.score=0;this.obstaclesPassed=0;this.passTimes=[];this.running=true;this.paused=false;this.reason=null;}
    spawn(){const lane=clamp(Math.floor(this.random()*3),0,2);const obstacle={id:this.nextId++,x:lane*64+2,y:-OBSTACLE_HEIGHT,w:60,h:OBSTACLE_HEIGHT,passed:false};this.obstacles.push(obstacle);return obstacle;}
    update(dt,input={}){
      if(!this.running||this.paused||!Number.isFinite(dt)||dt<=0)return;
      // Integrate to every spawn boundary. Swept contact covers the full
      // displacement, including a barrier traversing the road in one frame.
      let remaining=dt;
      while(remaining>1e-9&&this.running){
        const frameStep=Math.min(remaining,1/30),startDistance=distanceAt(this.elapsed),endDistance=distanceAt(this.elapsed+frameStep);
        let step=frameStep;
        if(endDistance+1e-8>=this.nextSpawn){
          if(startDistance>=this.nextSpawn-1e-8){this.spawn();this.nextSpawn+=330;continue;}
          let low=0,high=frameStep;for(let i=0;i<28;i++){const mid=(low+high)/2;if(distanceAt(this.elapsed+mid)<this.nextSpawn)low=mid;else high=mid;}step=high;
        }
        this.advance(step,input);remaining-=step;
        if(this.running&&this.distance>=this.nextSpawn-1e-6){this.spawn();this.nextSpawn+=330;}
      }
      this.passTimes=this.passTimes.filter(t=>this.elapsed-t<=5);
    }
    advance(dt,input){
      const oldTime=this.elapsed,dy=distanceAt(oldTime+dt)-distanceAt(oldTime),direction=(input.right?1:0)-(input.left?1:0);
      const dx=clamp(this.x+direction*350*dt,0,WIDTH-63)-this.x;
      const body={x:this.x+3,y:PLAYER_Y+4,w:PLAYER_WIDTH,h:PLAYER_HEIGHT};
      let first=Infinity;
      for(const o of this.obstacles)first=Math.min(first,contactTime(body,o,dx,0,0,dy));
      const portion=Number.isFinite(first)?first:1;
      this.x+=dx*portion;this.elapsed+=dt*portion;this.distance=distanceAt(this.elapsed);this.speed=speedAt(this.elapsed);this.maxSpeed=Math.max(this.maxSpeed,this.speed);
      const movement=dy*portion;
      for(const o of this.obstacles){
        const oldY=o.y;o.y+=movement;
        // An avoided barrier is counted once only after its trailing edge has
        // completely passed the bike. Collision wins at an equal timestamp.
        if(!o.passed&&oldY<=PLAYER_Y+94&&o.y>PLAYER_Y+94){o.passed=true;this.obstaclesPassed++;this.score=Math.min(SCORE_LIMIT,this.obstaclesPassed);this.passTimes.push(this.elapsed);}
      }
      this.obstacles=this.obstacles.filter(o=>o.y<HEIGHT+100);
      if(Number.isFinite(first)){this.running=false;this.reason='collision';}
    }
    get rate(){return this.passTimes.length/Math.min(5,Math.max(1,this.elapsed));}
    pause(){if(this.running)this.paused=true;}
    resume(){if(this.running)this.paused=false;}
    result(){return{score:this.score,elapsedMs:Math.round(this.elapsed*1000),obstaclesPassed:this.obstaclesPassed,maxSpeed:Math.round(this.maxSpeed*100)/100};}
  }
  return{Game,SCORE_LIMIT,WIDTH,HEIGHT,PLAYER_Y,INITIAL_SPEED,speedAt,distanceAt,contactTime};
});
